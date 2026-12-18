using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Diagnostics;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Core.Output;
using OpenTW.Protocol;
using OpenTW.Protocol.Output;
using OpenTW.Server;

#if OPENTW_WINDOWS_SERVICE
if (OperatingSystem.IsWindows() && args is ["--windows-service"])
{
    await WindowsServiceHost.RunAsync(RunServerAsync);
    return;
}
#endif

await RunServerAsync(args, CancellationToken.None);

static async Task RunServerAsync(string[] args, CancellationToken serviceStopping)
{
    var port = ParsePort(args);
    var statePath = ParseStatePath(args);
    var inactivityWarningDelay = ParseInactivityWarningDelay(args);
    var actorSaveInterval = ParseActorSaveInterval(args);
    var maximumSessions = ParseMaximumSessions(args);
    var dailyLogLineLimit = ParseDailyLogLineLimit(args);
    var healthPort = ParseHealthPort(args);
    var adminPort = ParseAdminPort(args);
    var adminBindAddress = ParseAdminBindAddress(args);
    var clientMapPort = ParseOptionalPort(args, "client-map-port", "OPENTW_CLIENT_MAP_PORT");
    var clientMapPublicUrlText = ParseOptionalAdminSetting(
        args,
        "client-map-public-url",
        "OPENTW_CLIENT_MAP_PUBLIC_URL");
    var clientMapOptions = ParseClientMapServiceOptions(args);
    var adminToken = ParseAdminToken(args);
    var adminCertificatePath = ParseOptionalAdminSetting(
        args,
        "admin-cert-path",
        "OPENTW_ADMIN_CERT_PATH");
    var adminCertificatePassword = ParseOptionalAdminSetting(
        args,
        "admin-cert-password",
        "OPENTW_ADMIN_CERT_PASSWORD");
    var adminPrivateKeyPath = ParseOptionalAdminSetting(
        args,
        "admin-key-path",
        "OPENTW_ADMIN_KEY_PATH");
    var adminUser = ParseAdminCredential(args, "admin-user", "OPENTW_ADMIN_USER", "admin");
    var adminPassword = ParseAdminCredential(
        args,
        "admin-password",
        "OPENTW_ADMIN_PASSWORD",
        "admin");
    var disabledAlienActorGames = ParseDisabledAlienActorGames(args);
    var autonomousActorsEnabled = !args.Contains(
        "--disable-autonomous-actors",
        StringComparer.OrdinalIgnoreCase);
    if (healthPort == port || adminPort == port || clientMapPort == port ||
        (healthPort is not null && adminPort == healthPort) ||
        (healthPort is not null && clientMapPort == healthPort) ||
        (adminPort is not null && clientMapPort == adminPort))
    {
        throw new ArgumentException(
            "Gameplay, health, and admin ports must be distinct.",
            nameof(args));
    }

    using var stateLease = StateFileLease.Acquire(statePath, "server");
    using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(serviceStopping);
    ServerShutdownCoordinator? shutdown = null;
    void RequestServerStop()
    {
        if (shutdown is null) cancellation.Cancel();
        else shutdown.RequestSignal();
    }
    using var terminateRegistration = OperatingSystem.IsWindows()
        ? null
        : PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            context.Cancel = true;
            RequestServerStop();
        });

    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        RequestServerStop();
    };

    var stateStore = new JsonGameStateStore(
        statePath,
        dailyLogLineLimit: dailyLogLineLimit);
    var adminControlStore = AdminControlStore.Load(statePath);
    var loadResult = await stateStore.LoadOrCreateDemoAsync(cancellation.Token);
    var games = new ConcurrentDictionary<string, OpenTwGame>(
        loadResult.Games,
        StringComparer.OrdinalIgnoreCase);
    ClientMapService? clientMapService = null;
    if (clientMapPort is not null || clientMapPublicUrlText is not null)
    {
        if (clientMapPort is null ||
            !Uri.TryCreate(clientMapPublicUrlText, UriKind.Absolute, out var clientMapPublicUrl))
        {
            throw new ArgumentException(
                "Client-map port and an absolute client-map public URL must be configured together.",
                nameof(args));
        }

        clientMapService = new ClientMapService(
            games,
            statePath + ".client-maps",
            clientMapPublicUrl,
            options: clientMapOptions);
        clientMapService.PrepareAll();
    }
    var disabledAlienActorsChanged = 0;
    foreach (var game in games.Values)
    {
        game.RequireExternCheckpoint();
        game.ConfigureDailyLogLineLimit(dailyLogLineLimit);
        if (disabledAlienActorGames.Contains(game.Key))
        {
            disabledAlienActorsChanged = checked(
                disabledAlienActorsChanged + game.DisableAlienActors());
        }
    }
    var alienTradersAdded = autonomousActorsEnabled
        ? games.Values.Sum(game => game.EnsureAlienTraders())
        : 0;
    var runtimeMetrics = new ServerRuntimeMetrics();
    RuntimeGameAdministration? administrationEvents = null;
    await using var saveCoordinator = new GameStateSaveCoordinator(
        stateStore,
        games,
        onSaveError: exception =>
        {
            runtimeMetrics.RecordSaveFailure();
            Console.Error.WriteLine($"OpenTW state save failed: {exception.Message}");
            if (administrationEvents is not null)
            {
                _ = administrationEvents.PublishSystemEventAsync(
                    "persistence.failed",
                    null,
                    new { error = exception.Message });
            }
        },
        onSaveCompleted: duration =>
        {
            runtimeMetrics.RecordSave(duration);
            if (administrationEvents is not null)
            {
                _ = administrationEvents.PublishSystemEventAsync(
                    "persistence.completed",
                    null,
                    new { durationMilliseconds = duration.TotalMilliseconds });
            }
        });
    var explicitBackupRestore = stateStore.BackupRestoreRequiresAcknowledgement;
    if (loadResult.UsedBackup || explicitBackupRestore)
    {
        await adminControlStore.InvalidatePendingWorkAfterGameplayRestoreAsync(cancellation.Token);
        // Invalidate old editing tokens before publishing recovered state. A failed
        // checkpoint may retry this step, but must never retain a stale revision.
        foreach (var key in games.Keys.Order(StringComparer.OrdinalIgnoreCase))
        {
            await adminControlStore.RecordMutationAsync(
                "server", "backup-recovery.invalidate-revisions", key,
                ["configuration", "universe", "players"],
                "game.backup.recovery.started", new { reason = explicitBackupRestore ? "explicit-cli-restore" : "primary-unreadable" },
                null, cancellation.Token);
        }
        if (loadResult.UsedBackup)
            await saveCoordinator.FlushAsync(cancellation.Token);
        else if (alienTradersAdded > 0 || disabledAlienActorsChanged > 0)
            saveCoordinator.RequestSave();
        await adminControlStore.RecordEventAsync(
            "persistence.backup.recovered", null, 0,
            new { gameCount = games.Count }, cancellation.Token);
        if (explicitBackupRestore) stateStore.AcknowledgeBackupRestore();
    }
    else if (alienTradersAdded > 0 || disabledAlienActorsChanged > 0 ||
        (loadResult.LoadedSnapshot &&
         !await stateStore.UsesShardedStateAsync(cancellation.Token)))
    {
        saveCoordinator.RequestSave();
    }

    var timedActionPump = PumpActorsAsync(
        "timed-action",
        games,
        saveCoordinator,
        game => game.AdvanceTimedActions(),
        (game, exception) =>
        {
            runtimeMetrics.RecordActorFault();
            Console.Error.WriteLine($"OpenTW timed action failed for game {game.Key}: {exception}");
        },
        cancellation.Token,
        interval: TimeSpan.FromMilliseconds(25),
        saveInterval: actorSaveInterval);
    var alienActorPump = autonomousActorsEnabled ? PumpActorsAsync(
        "alien",
        games,
        saveCoordinator,
        game => game.AdvanceAlienActors(),
        (game, exception) =>
        {
            runtimeMetrics.RecordActorFault();
            Console.Error.WriteLine($"OpenTW alien actor failed for game {game.Key}: {exception}");
        },
        cancellation.Token,
        interval: TimeSpan.FromMilliseconds(25),
        saveInterval: actorSaveInterval) : Task.CompletedTask;
    var alienReactionPump = autonomousActorsEnabled ? PumpActorsAsync(
        "alien-reaction",
        games,
        saveCoordinator,
        game => game.AdvanceAlienReactions(),
        (game, exception) =>
        {
            runtimeMetrics.RecordActorFault();
            Console.Error.WriteLine($"OpenTW alien reaction failed for game {game.Key}: {exception}");
        },
        cancellation.Token,
        interval: TimeSpan.FromMilliseconds(25),
        saveInterval: actorSaveInterval) : Task.CompletedTask;
    var federationActorPump = autonomousActorsEnabled ? PumpActorsAsync(
        "federation",
        games,
        saveCoordinator,
        game => game.AdvanceFederationActors(),
        (game, exception) =>
        {
            runtimeMetrics.RecordActorFault();
            Console.Error.WriteLine($"OpenTW federation actor failed for game {game.Key}: {exception}");
        },
        cancellation.Token,
        saveInterval: actorSaveInterval) : Task.CompletedTask;
    var maintenanceActorPump = autonomousActorsEnabled ? PumpActorsAsync(
        "maintenance",
        games,
        saveCoordinator,
        game => saveCoordinator.TryAdvanceMaintenance(game, cancellation.Token),
        (game, exception) =>
        {
            runtimeMetrics.RecordActorFault();
            Console.Error.WriteLine($"OpenTW maintenance actor failed for game {game.Key}: {exception}");
        },
        cancellation.Token,
        saveInterval: actorSaveInterval,
        takesGameGate: true) : Task.CompletedTask;
    var sessionGate = new RuntimeSessionGate();
    var activeClients = new ActiveClientRegistry(
        exception =>
        {
            runtimeMetrics.RecordClientFault();
            Console.Error.WriteLine($"OpenTW client session failed: {exception}");
        });
    var healthPump = healthPort is null
        ? Task.CompletedTask
        : OperationalHealthServer.Start(
            healthPort.Value,
            () => runtimeMetrics.Capture(activeClients.Count, maximumSessions, games),
            cancellation.Token);
    var adminSessions = new AdminSessionRegistry(
        (type, key, payload) => administrationEvents!.PublishSystemEventAsync(type, key, payload),
        serverAdmissionAllowed: () => shutdown?.Status.Pending != true);
    shutdown = new ServerShutdownCoordinator(
        adminSessions.BroadcastServerNoticeAsync, cancellation.Cancel,
        (int)ParseClientMapLong(args, "shutdown-delay-seconds", "OPENTW_SHUTDOWN_DELAY_SECONDS", 60, 0, 300));
    var shutdownPump = shutdown.RunAsync(cancellation.Token);
    var administration = new RuntimeGameAdministration(
        games,
        saveCoordinator,
        adminSessions,
        adminControlStore,
        dailyLogLineLimit: dailyLogLineLimit);
    administrationEvents = administration;
    await administration.RecoverPendingAdministrationAsync(cancellation.Token);
    await using var adminOperations = new AdminOperationService(
        adminControlStore,
        administration,
        adminSessions,
        saveCoordinator);
    var adminIdentities = adminPort is null ? null : AdminIdentityStore.Load(statePath, adminUser, adminPassword);
    var adminPump = adminPort is null
        ? Task.CompletedTask
        : AdminWebServer.Start(
            adminPort.Value,
            administration,
            adminControlStore,
            adminSessions,
            adminOperations,
            adminToken,
            adminUser,
            adminPassword,
            adminCertificatePath,
            adminCertificatePassword,
            adminPrivateKeyPath,
            cancellation.Token,
            adminIdentities,
            shutdown,
            adminBindAddress);
    var clientMapPump = clientMapService is null || clientMapPort is null
        ? Task.CompletedTask
        : ClientMapDataServer.Start(
            clientMapPort.Value,
            clientMapService,
            loopbackOnly: true,
            cancellation.Token);

    var listener = new TcpListener(IPAddress.Any, port);
    listener.Start();

    Console.WriteLine($"OpenTW server listening on 0.0.0.0:{port}");
    Console.WriteLine(
        loadResult.LoadedSnapshot
            ? $"State loaded from {(loadResult.UsedBackup ? stateStore.BackupPath : stateStore.StatePath)}"
            : $"No prior state found; using a new demo game at {stateStore.StatePath}");
    Console.WriteLine($"Server-controlled alien traders initialized: {alienTradersAdded} added.");
    Console.WriteLine($"Maximum simultaneous sessions: {maximumSessions:N0}");
    Console.WriteLine($"Daily log line limit: {dailyLogLineLimit:N0}");
    Console.WriteLine("Connect with: nc localhost " + port);
    Console.WriteLine("Press Ctrl+C to stop.");

    try
    {
        while (!cancellation.IsCancellationRequested)
        {
            var client = await listener.AcceptTcpClientAsync(cancellation.Token);
            if (shutdown!.Status.Pending)
            {
                await RejectClientForMaintenanceAsync(client, cancellation.Token,
                    "\r\nThe server is shutting down. Please reconnect later.\r\n");
                continue;
            }
            if (!sessionGate.TryEnterSession(out var sessionLease) || sessionLease is null)
            {
                await RejectClientForMaintenanceAsync(client, cancellation.Token);
                continue;
            }

            if (activeClients.Count >= maximumSessions)
            {
                sessionLease.Dispose();
                runtimeMetrics.RecordRejectedSession();
                await RejectClientAtCapacityAsync(client, cancellation.Token);
                continue;
            }

            runtimeMetrics.RecordAcceptedSession();
            activeClients.Start(async () =>
            {
                using (sessionLease)
                {
                    await HandleClientAsync(
                        client,
                        games,
                        saveCoordinator,
                        adminSessions,
                        inactivityWarningDelay,
                        runtimeMetrics,
                        clientMapService,
                        () => adminIdentities?.Settings.ServerName ?? "OpenTW",
                        () => adminIdentities?.Settings.PublicOnlineNamesVisible ?? true,
                        maximumSessions,
                        cancellation.Token);
                }
            });
        }
    }
    catch (OperationCanceledException)
    {
        // Normal shutdown path.
    }
    finally
    {
        cancellation.Cancel();
        listener.Stop();
        await shutdownPump;
        await timedActionPump;
        await alienActorPump;
        await alienReactionPump;
        await federationActorPump;
        await maintenanceActorPump;
        if (activeClients.Count > 0)
        {
            Console.WriteLine($"Waiting for {activeClients.Count:N0} active client session(s) to stop.");
        }

        await activeClients.DrainAsync();
        await healthPump;
        try
        {
            await adminPump;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The shutdown signal may arrive while ASP.NET is still starting.
        }
        await clientMapPump;
        clientMapService?.Dispose();
        Console.WriteLine("All client sessions stopped.");
    }
}

static async Task RejectClientForMaintenanceAsync(
    TcpClient client,
    CancellationToken cancellationToken,
    string? notice = null)
{
    using (client)
    {
        using var trace = CrawlerSessionTrace.TryCreate(client.Client.RemoteEndPoint);
        using var stream = trace?.OpenStream(client) ?? client.GetStream();
        trace?.Record("rejected", new { reason = "maintenance" });
        client.NoDelay = true;
        var message = AsciiClientOutputRenderer.Plain.Render(
            TerminalOutput.FromText(
                notice ?? "\r\nOpenTW game administration is in progress. Please reconnect shortly.\r\n"));
        try
        {
            await stream.WriteAsync(message, cancellationToken);
        }
        catch (Exception exception) when (
            exception is IOException or SocketException or OperationCanceledException)
        {
            // The rejected client disconnected or the server stopped.
        }
    }
}

static async Task RejectClientAtCapacityAsync(
    TcpClient client,
    CancellationToken cancellationToken)
{
    using (client)
    {
        using var trace = CrawlerSessionTrace.TryCreate(client.Client.RemoteEndPoint);
        using var stream = trace?.OpenStream(client) ?? client.GetStream();
        trace?.Record("rejected", new { reason = "capacity" });
        client.NoDelay = true;
        var message = AsciiClientOutputRenderer.Plain.Render(
            TerminalOutput.FromText(
                "\r\nOpenTW server is at session capacity. Please try again later.\r\n"));
        try
        {
            await stream.WriteAsync(message, cancellationToken);
        }
        catch (Exception exception) when (
            exception is IOException or SocketException or OperationCanceledException)
        {
            // The rejected client disconnected or the server stopped.
        }
    }
}

static async Task PumpActorsAsync(
    string actorName,
    IReadOnlyDictionary<string, OpenTwGame> games,
    GameStateSaveCoordinator saveCoordinator,
    Func<OpenTwGame, int> advance,
    Action<OpenTwGame, Exception> onActorError,
    CancellationToken cancellationToken,
    TimeSpan? interval = null,
    TimeSpan? saveInterval = null,
    bool takesGameGate = false)
{
    ArgumentException.ThrowIfNullOrWhiteSpace(actorName);
    ArgumentNullException.ThrowIfNull(onActorError);
    using var timer = new PeriodicTimer(interval ?? TimeSpan.FromSeconds(1));
    var checkpointInterval = saveInterval ?? TimeSpan.FromSeconds(30);
    var lastSaveRequest = Stopwatch.GetTimestamp();
    var gamesWithUnsavedChanges = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    try
    {
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            foreach (var game in games.Values)
            {
                try
                {
                    var changes = takesGameGate ? advance(game) :
                        game.TryAdvanceBackgroundActors(advance, out var count) ? count : 0;
                    if (changes > 0)
                    {
                        gamesWithUnsavedChanges.Add(game.Key);
                    }
                }
                catch (Exception exception) when (
                    exception is not OperationCanceledException ||
                    !cancellationToken.IsCancellationRequested)
                {
                    onActorError(game, exception);
                }
            }
            if (gamesWithUnsavedChanges.Count > 0 &&
                Stopwatch.GetElapsedTime(lastSaveRequest) >= checkpointInterval)
            {
                saveCoordinator.RequestSave(gamesWithUnsavedChanges);
                lastSaveRequest = Stopwatch.GetTimestamp();
                gamesWithUnsavedChanges.Clear();
            }
        }
    }
    catch (OperationCanceledException)
    {
        // Normal shutdown path.
    }
    finally
    {
        if (gamesWithUnsavedChanges.Count > 0)
        {
            saveCoordinator.RequestSave(gamesWithUnsavedChanges);
        }
    }
}

static async Task HandleClientAsync(
    TcpClient client,
    IReadOnlyDictionary<string, OpenTwGame> games,
    GameStateSaveCoordinator saveCoordinator,
    AdminSessionRegistry adminSessions,
    TimeSpan inactivityWarningDelay,
    ServerRuntimeMetrics runtimeMetrics,
    ClientMapService? clientMapService,
    Func<string> serverNameProvider,
    Func<bool> publicOnlineNamesVisibleProvider,
    int maximumSessions,
    CancellationToken cancellationToken)
{
    var remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
    var traceCommands = Environment.GetEnvironmentVariable("OPENTW_TRACE_COMMANDS") == "1";
    Console.WriteLine($"Client connected: {remote}");

    using (client)
    {
        client.NoDelay = true;

        using var trace = CrawlerSessionTrace.TryCreate(client.Client.RemoteEndPoint);
        using var networkStream = trace?.OpenStream(client) ?? client.GetStream();
        var reader = new TelnetInputReader();
        var remoteAddress = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
        var basicCrawlerMenuPresentation = CrawlerSessionTrace.Matches(
            remoteAddress,
            Environment.GetEnvironmentVariable("OPENTW_CRAWLER_BASIC_MENU_IPS"));
        using var clientCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        OpenTwSession? session = null;
        session = new OpenTwSession(
            games,
            requireAccountPasswords: true,
            inactivityWarningDelay: inactivityWarningDelay,
            presentStartupSequence: true,
            gameAdmissionAllowed: key => adminSessions.CanEnterGame(session!, key),
            clientMapDescriptorProvider: clientMapService is null
                ? null
                : game => clientMapService.IssueDescriptor(
                    game,
                    remoteAddress?.ToString() ?? remote),
            serverNameProvider: serverNameProvider,
            maximumSessions: maximumSessions,
            publicPresenceProvider: adminSessions.ListPublicPlayers,
            publicOnlineNamesVisibleProvider: publicOnlineNamesVisibleProvider,
            basicCrawlerMenuPresentation: basicCrawlerMenuPresentation);
        if (trace is not null)
        {
            trace.CaptureContent = () => session.ActiveGameKey is null && session.PendingGameKey is null &&
                session.State != "AwaitingName" && session.InputMode != InputDispatchMode.Password;
            trace.Context = () => new
            {
                state = session.InputContextKey,
                inputMode = session.InputMode.ToString(),
                game = session.ActiveGameKey ?? session.PendingGameKey
            };
            trace.Record("session.initialized", new
            {
                serverType = OpenTwProduct.Identity,
                basicCrawlerMenuPresentation
            });
        }
        using var stream = new ObservedSessionStream(
            networkStream, () => session.ActiveGameKey,
            (scope, bytes) => adminSessions.ObserveOutput(session, scope, bytes));
        using var outputWriteLock = new SemaphoreSlim(1, 1);
        var clientToken = clientCancellation.Token;
        await using var clientOutput = new ClientOutputQueue(
            stream.WriteScopedAsync,
            () => session.ActiveGameKey,
            outputWriteLock,
            clientToken,
            error =>
            {
                trace?.Record("output.failed", new { type = error.GetType().Name, error.Message });
                clientCancellation.Cancel();
            });
        var responseTiming = new ClientResponseTiming(clientOutput);
        using var adminSessionLease = adminSessions.Register(
            session, remote, clientCancellation,
            async (notice, token) =>
            {
                await clientOutput.EnqueueAsync(
                    AsciiClientOutputRenderer.Plain.Render(TerminalOutput.FromText(notice)),
                    ClientResponseTiming.GetOutboundLatencyMilliseconds(session.LatencyMilliseconds),
                    session.OutputBandwidthBitsPerSecond, Stopwatch.GetTimestamp(), token);
                await clientOutput.FlushAsync(token);
            });
        await using var clientInput = new ClientInputQueue(stream, clientToken, trace);
        var pendingOutputPump = PumpPendingOutputAsync(
            session,
            clientInput,
            responseTiming,
            clientToken);
        var inactivityPump = PumpInactivityAsync(
            session,
            clientInput,
            responseTiming,
            clientCancellation,
            clientToken,
            trace);

        try
        {
            // The compatibility handshake sends a NUL probe before its Telnet option block.
            // Some clients use that first application byte to finish negotiation.
            await WriteBytesAsync(stream, TelnetNegotiation.ProtocolProbe, outputWriteLock, clientToken);
            await Task.Delay(TimeSpan.FromMilliseconds(35), clientToken);
            await WriteBytesAsync(
                stream,
                TelnetNegotiation.ComposeLoginPacket(session.ConnectedText()),
                outputWriteLock,
                clientToken);

            await foreach (var chunk in clientInput.ReadAllAsync(clientToken))
            {
                using (chunk)
                {
                    var buffer = chunk.Buffer;
                    var read = chunk.RemainingCount;
                    var readEnd = chunk.Count;
                    session.RegisterActivity();
                    await responseTiming.WaitForInboundBlockAsync(
                        session.LatencyMilliseconds,
                        session.InputBandwidthBitsPerSecond,
                        read,
                        chunk.ReceivedTimestamp,
                        clientToken);
                    var outboundBlockLatencyPending = true;
                    for (var i = chunk.Offset; i < readEnd; i++)
                    {
                        var value = buffer[i];
                        var inputMode = session.InputMode;
                        foreach (var input in reader.Read(
                            value,
                            inputMode,
                            session.GameEntryDuplicatePrefix,
                            session.PreserveLeadingSpaceInBufferedInput,
                            session.ImmediateBufferedInputCommands,
                            chunk.ReceivedTimestamp,
                            session.GameEntryAcceptedCharacters,
                            session.CurrentNumericInputRange,
                            session.CurrentTextInputMaximumLength,
                            session.CurrentInputAllowsGlobalCommands))
                        {
                            trace?.Record("input.parsed", new
                            {
                                input.Text,
                                input.Submit,
                                input.WasImmediateCommand,
                                input.EchoText,
                                rawByte = value
                            });
                            var echoInput =
                                value == 145 ||
                                session.EchoCurrentBufferedInput ||
                                inputMode is not (InputDispatchMode.Line or
                                    InputDispatchMode.Password or
                                    InputDispatchMode.GameEntryMenuLine);
                            if (!input.Submit && echoInput && input.EchoText.Length > 0)
                            {
                                await WriteInputEchoAsync(
                                    input.EchoText,
                                    session.PreserveCommunicationInputEchoColor,
                                    session.GetInputEchoAnsiSequence(input.EchoText),
                                    SelectOutputRenderer(session),
                                    responseTiming,
                                    session.LatencyMilliseconds,
                                    session.OutputBandwidthBitsPerSecond,
                                    clientToken);
                            }

                            if (!input.Submit)
                            {
                                continue;
                            }

                            runtimeMetrics.RecordCommand();
                            SessionResponse response;
                            var inputEchoAnsiSequence = session.GetInputEchoAnsiSequence(input.EchoText);
                            var commandReceivedTimestamp = Stopwatch.GetTimestamp();
                            session.BeginSubmittedResponse();
                            try
                            {
                                bool suppressInlineTerminator =
                                    session.SuppressInlineTerminatorAfterImmediateInput;
                                string inputContextBefore = session.InputContextKey;
                                var nextQueuedInput = clientInput.NextPendingInput;
                                var pendingDisplayAbortRequested = PendingDisplayAbort.ShouldAbort(
                                    session.AbortDisplayOnKeysAll,
                                    buffer.AsSpan(i + 1, readEnd - i - 1),
                                    nextQueuedInput);
                                var pendingClientInputAvailable =
                                    clientInput.HasPendingGameplayInput(
                                        buffer.AsSpan(i + 1, readEnd - i - 1),
                                        input.WasImmediateCommand &&
                                            reader.WillIgnoreNextTerminator(inputMode));
                                trace?.Record("command.begin", new
                                {
                                    input.Text,
                                    inputContextBefore,
                                    pendingDisplayAbortRequested,
                                    pendingClientInputAvailable
                                });
                                response = session.HandleLine(
                                    input.Text,
                                    pendingDisplayAbortRequested,
                                    pendingClientInputAvailable);
                                trace?.Record("command.result", new
                                {
                                    durationMs = Stopwatch.GetElapsedTime(commandReceivedTimestamp).TotalMilliseconds,
                                    response.Disconnect,
                                    response.DiscardPendingInput,
                                    response.PreserveNextTerminator,
                                    text = response.Output.ToPlainText(),
                                    elements = response.Output.Elements.Select(element => element.Kind.ToString()).ToArray()
                                });
                                adminSessions.NotifyChanged(session);
                                if (traceCommands)
                                {
                                    Console.WriteLine(
                                        $"TRACE input context={inputContextBefore} text={EscapeTraceText(inputMode == InputDispatchMode.Password ? "[redacted]" : input.Text)}");
                                    Console.WriteLine(
                                        $"TRACE output text={EscapeTraceText(inputMode == InputDispatchMode.Password || input.Text.Trim() == "+" ? "[redacted]" : response.Output.ToPlainText())}");
                                }
                                if (input.WasImmediateCommand &&
                                    (response.PreserveNextTerminator ||
                                        !session.InputContextKey.Equals(
                                            inputContextBefore,
                                            StringComparison.Ordinal)))
                                {
                                    var hasInlineTerminator =
                                        !response.PreserveNextTerminator &&
                                        i + 1 < readEnd &&
                                        buffer[i + 1] is (byte)'\r' or (byte)'\n';
                                    var shouldRetargetInlineTerminator =
                                        input.WasNumericEndpoint || suppressInlineTerminator ||
                                        inputMode is InputDispatchMode.SingleCharacterOrEnter or
                                            InputDispatchMode.Pause ||
                                        inputMode == InputDispatchMode.SingleCharacter &&
                                        session.InputMode == InputDispatchMode.Pause;
                                    if (hasInlineTerminator && shouldRetargetInlineTerminator)
                                    {
                                        reader.RetargetIgnoredTerminator(session.InputMode);
                                    }
                                    else
                                    {
                                        reader.NotifyInputContextChanged();
                                    }
                                }
                                var changedGameKey = session.ActiveGameKey ?? session.PendingGameKey;
                                if (changedGameKey is not null)
                                {
                                    saveCoordinator.RequestSaveAfterIdle(changedGameKey);
                                }
                                var actionDelayInterruptedByBufferedInput =
                                    response.InterruptActionDelayOnInput &&
                                    TryConsumeBufferedActionDelayInput(
                                        reader,
                                        buffer,
                                        ref i,
                                        readEnd,
                                        session.AbortDisplayOnKeysAll,
                                        chunk.ReceivedTimestamp);
                                var submittedResponse = AbortPendingDisplay(
                                    response,
                                    session.AbortDisplayOnKeysAll,
                                    buffer.AsSpan(i + 1, readEnd - i - 1),
                                    clientInput.NextPendingInput,
                                    session.CurrentPrompt,
                                    input.Text);
                                trace?.Record("output.selected", new
                                {
                                    submittedResponse.DiscardPendingInput,
                                    text = submittedResponse.Output.ToPlainText(),
                                    submittedResponse.ActionDelayMilliseconds,
                                    actionDelayInterruptedByBufferedInput
                                });
                                if (traceCommands)
                                {
                                    Console.WriteLine(
                                        $"TRACE response discard={submittedResponse.DiscardPendingInput} " +
                                        $"elements={string.Join(',', submittedResponse.Output.Elements.Select(element => element.Kind))}");
                                }
                                var writeResult = await WriteSubmittedResponseAsync(
                                    input.EchoText,
                                    inputEchoAnsiSequence,
                                    echoInput,
                                    submittedResponse,
                                    SelectOutputRenderer(session),
                                    responseTiming,
                                    session.OutputBandwidthBitsPerSecond,
                                    commandReceivedTimestamp,
                                    outboundBlockLatencyPending,
                                    clientInput,
                                    actionDelayInterruptedByBufferedInput,
                                    session.AbortDisplayOnKeysAll,
                                    clientToken);
                                trace?.Record("output.completed", new
                                {
                                    delivery = "queued",
                                    durationMs = Stopwatch.GetElapsedTime(commandReceivedTimestamp).TotalMilliseconds,
                                    writeResult.QueuedBytes,
                                    writeResult.ActionDelayInterrupted,
                                    writeResult.ConsumedInputTimestamp
                                });
                                if (writeResult.QueuedBytes)
                                {
                                    outboundBlockLatencyPending = false;
                                }
                                if (submittedResponse.ActionDelayKind != GameActionDelayKind.None &&
                                    submittedResponse.ActionDelayMilliseconds > 0)
                                {
                                    session.CompleteActionDelay(submittedResponse.ActionDelayKind);
                                    if (changedGameKey is not null)
                                    {
                                        saveCoordinator.RequestSaveAfterIdle(changedGameKey);
                                    }
                                }
                                if (writeResult.ActionDelayInterrupted)
                                {
                                    reader.IgnoreTerminatorAfterConsumedInput(
                                        session.InputMode,
                                        writeResult.ConsumedInputTimestamp);
                                }
                            }
                            finally
                            {
                                session.EndSubmittedResponse();
                            }

                            if (response.Disconnect)
                            {
                                trace?.Record("disconnect", new { reason = "command" });
                                await clientOutput.FlushAsync(clientToken);
                                return;
                            }

                            if (response.DiscardPendingInput)
                            {
                                trace?.Record("input.discardInline", new { count = readEnd - i - 1 });
                                reader.NotifyInputContextChanged();
                                clientInput.DiscardReceivedThrough(commandReceivedTimestamp);
                                i = readEnd;
                                break;
                            }

                        }
                    }

                    reader.CompleteRead();
                }
            }
        }
        catch (IOException error)
        {
            trace?.Record("disconnect", new { reason = "io", error.Message });
        }
        catch (SocketException error)
        {
            trace?.Record("disconnect", new { reason = "socket", error.Message });
        }
        catch (OperationCanceledException)
        {
            trace?.Record("disconnect", new { reason = cancellationToken.IsCancellationRequested ? "serverShutdown" : "sessionCancelled" });
        }
        catch (Exception error)
        {
            trace?.Record("session.error", new { type = error.GetType().Name, error.Message, error.StackTrace });
            throw;
        }
        finally
        {
            clientCancellation.Cancel();
            await Task.WhenAll(pendingOutputPump, inactivityPump);
            trace?.Record("session.closed");
            var disconnectedGameKey = session.ActiveGameKey ?? session.PendingGameKey;
            session.Close();
            if (disconnectedGameKey is not null)
            {
                saveCoordinator.RequestSave(disconnectedGameKey);
            }
            Console.WriteLine($"Client disconnected: {remote}");
        }
    }
}

static bool TryConsumeBufferedActionDelayInput(
    TelnetInputReader reader,
    byte[] buffer,
    ref int currentIndex,
    int readEnd,
    bool abortOnAllKeys,
    long receivedTimestamp)
{
    var pendingStart = currentIndex + 1;
    if (pendingStart < readEnd &&
        ((buffer[currentIndex] == (byte)'\r' && buffer[pendingStart] == (byte)'\n') ||
         (buffer[currentIndex] == (byte)'\n' && buffer[pendingStart] == (byte)'\r')))
    {
        pendingStart++;
    }

    if (!PendingDisplayAbort.ShouldAbort(
        abortOnAllKeys,
        buffer.AsSpan(pendingStart, readEnd - pendingStart)))
    {
        return false;
    }

    for (var index = pendingStart; index < readEnd; index++)
    {
        foreach (var input in reader.Read(
            buffer[index],
            InputDispatchMode.Pause,
            receivedTimestamp: receivedTimestamp))
        {
            if (!input.Submit)
            {
                continue;
            }

            currentIndex = index;
            return true;
        }
    }

    return false;
}

static string EscapeTraceText(string value) => value
    .Replace("\\", "\\\\", StringComparison.Ordinal)
    .Replace("\r", "\\r", StringComparison.Ordinal)
    .Replace("\n", "\\n", StringComparison.Ordinal);

static SessionResponse AbortPendingDisplay(
    SessionResponse response,
    bool abortOnAllKeys,
    ReadOnlySpan<byte> pendingInput,
    byte? nextQueuedInput,
    string activePrompt,
    string submittedInput = "")
{
    var result = response.DiscardPendingInput
        ? response
        : PendingDisplayAbort.Apply(
            response,
            abortOnAllKeys,
            pendingInput,
            nextQueuedInput,
            activePrompt,
            submittedInput);
    if (!result.DiscardPendingInput || activePrompt.Length == 0)
    {
        return result;
    }

    var text = result.Output.ToPlainText();
    var promptIndex = text.LastIndexOf(activePrompt, StringComparison.Ordinal);
    if (promptIndex <= 0)
    {
        return result;
    }

    var outputBuilder = new TerminalOutputBuilder();
    var body = text[..promptIndex];
    var lineStart = 0;
    while (lineStart < body.Length)
    {
        var lineEnd = body.IndexOf("\r\n", lineStart, StringComparison.Ordinal);
        if (lineEnd < 0)
        {
            outputBuilder.AppendText(body[lineStart..]);
            break;
        }

        lineEnd += 2;
        outputBuilder
            .AppendText(body[lineStart..lineEnd])
            .AppendPause(TimeSpan.FromMilliseconds(25));
        lineStart = lineEnd;
    }

    var output = outputBuilder
        .AppendText(text[promptIndex..])
        .ToOutput();
    return result with { Output = output };
}

static async Task<SubmittedResponseWriteResult> WriteSubmittedResponseAsync(
    string inputEcho,
    string? inputEchoAnsiSequence,
    bool echoInput,
    SessionResponse response,
    IClientOutputRenderer renderer,
    ClientResponseTiming responseTiming,
    int outputBandwidthBitsPerSecond,
    long commandReceivedTimestamp,
    bool applyBlockLatency,
    ClientInputQueue clientInput,
    bool actionDelayAlreadyInterrupted,
    bool abortActionDelayOnAllKeys,
    CancellationToken cancellationToken)
{
    var output = echoInput && !response.SuppressInputEcho
        ? SubmittedResponseOutput.WithoutRepeatedBooleanEcho(inputEcho, response.Output)
        : response.Output;
    var echoBytes = echoInput && !response.SuppressInputEcho && inputEcho.Length > 0
        ? inputEchoAnsiSequence is null
            ? renderer.RenderText(inputEcho)
            : renderer.Render(new TerminalOutputBuilder()
                .AppendAnsiSequence(inputEchoAnsiSequence)
                .AppendPreformattedText(inputEcho)
                .AppendAnsiSequence("\u001b[0m")
                .ToOutput())
        : [];
    var separatorBytes = echoInput &&
        !response.SuppressInputEcho &&
        SubmittedResponseOutput.NeedsInputEchoSeparator(inputEcho, output)
            ? renderer.RenderText("\r\n")
            : [];

    var pendingBytes = new List<byte>(echoBytes.Length + separatorBytes.Length + 256);
    pendingBytes.AddRange(echoBytes);
    pendingBytes.AddRange(separatorBytes);
    var pendingOutputElements = new List<TerminalOutputElement>();
    var queuedBytes = false;
    var firstWrite = true;
    var bufferedActionDelayInterruptAvailable = actionDelayAlreadyInterrupted;
    var actionDelayInterrupted = false;
    long consumedInputTimestamp = actionDelayAlreadyInterrupted
        ? commandReceivedTimestamp
        : 0;

    foreach (var element in output.Elements)
    {
        if (element.Kind != TerminalOutputElementKind.Delay)
        {
            pendingOutputElements.Add(element);
            continue;
        }

        if (pendingOutputElements.Count > 0)
        {
            pendingBytes.AddRange(renderer.Render(TerminalOutput.FromElements(pendingOutputElements)));
            pendingOutputElements.Clear();
        }

        if (pendingBytes.Count > 0)
        {
            var writeResult = await WriteSemanticBytesAsync(
                pendingBytes.ToArray(),
                firstWrite && applyBlockLatency
                    ? ClientResponseTiming.GetOutboundLatencyMilliseconds(response.LatencyMilliseconds)
                    : 0,
                firstWrite && !bufferedActionDelayInterruptAvailable
                    ? response.ActionDelayMilliseconds
                    : 0,
                commandReceivedTimestamp,
                responseTiming,
                outputBandwidthBitsPerSecond,
                cancellationToken,
                firstWrite ? clientInput : null,
                firstWrite && response.InterruptActionDelayOnInput,
                abortActionDelayOnAllKeys);
            if (firstWrite && response.ActionDelayMilliseconds > 0 &&
                bufferedActionDelayInterruptAvailable)
            {
                bufferedActionDelayInterruptAvailable = false;
                actionDelayInterrupted = true;
            }
            actionDelayInterrupted |= writeResult.ActionDelayInterrupted;
            if (writeResult.ConsumedInputTimestamp > 0)
            {
                consumedInputTimestamp = writeResult.ConsumedInputTimestamp;
            }
            queuedBytes = true;
            firstWrite = false;
            pendingBytes.Clear();
        }

        if (element.Delay > TimeSpan.Zero && element.InterruptDelayOnInput)
        {
            if (bufferedActionDelayInterruptAvailable)
            {
                bufferedActionDelayInterruptAvailable = false;
                actionDelayInterrupted = true;
            }
            else
            {
                var consumedInput = await clientInput.WaitAndConsumeInputAsync(
                    element.Delay,
                    abortActionDelayOnAllKeys,
                    cancellationToken);
                if (consumedInput is ConsumedClientInput consumed)
                {
                    actionDelayInterrupted = true;
                    consumedInputTimestamp = consumed.ReceivedTimestamp;
                }
            }
        }
        else if (element.Delay > TimeSpan.Zero)
        {
            await Task.Delay(element.Delay, cancellationToken);
        }
        else
        {
            await Task.Yield();
        }
    }

    if (pendingOutputElements.Count > 0)
    {
        pendingBytes.AddRange(renderer.Render(TerminalOutput.FromElements(pendingOutputElements)));
    }

    if (pendingBytes.Count > 0)
    {
        var writeResult = await WriteSemanticBytesAsync(
            pendingBytes.ToArray(),
            firstWrite && applyBlockLatency
                ? ClientResponseTiming.GetOutboundLatencyMilliseconds(response.LatencyMilliseconds)
                : 0,
            firstWrite && !bufferedActionDelayInterruptAvailable
                ? response.ActionDelayMilliseconds
                : 0,
            commandReceivedTimestamp,
            responseTiming,
            outputBandwidthBitsPerSecond,
            cancellationToken,
            firstWrite ? clientInput : null,
            firstWrite && response.InterruptActionDelayOnInput,
            abortActionDelayOnAllKeys);
        if (firstWrite && response.ActionDelayMilliseconds > 0 &&
            bufferedActionDelayInterruptAvailable)
        {
            bufferedActionDelayInterruptAvailable = false;
            actionDelayInterrupted = true;
        }
        actionDelayInterrupted |= writeResult.ActionDelayInterrupted;
        if (writeResult.ConsumedInputTimestamp > 0)
        {
            consumedInputTimestamp = writeResult.ConsumedInputTimestamp;
        }
        queuedBytes = true;
    }

    return new SubmittedResponseWriteResult(
        queuedBytes,
        actionDelayInterrupted,
        consumedInputTimestamp);
}

static async Task PumpInactivityAsync(
    OpenTwSession session,
    ClientInputQueue clientInput,
    ClientResponseTiming responseTiming,
    CancellationTokenSource clientCancellation,
    CancellationToken cancellationToken,
    CrawlerSessionTrace? trace = null)
{
    try
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (session.TryGetInactivityResponse(out var response))
            {
                trace?.Record("timeout.response", new { response.Disconnect, text = response.Output.ToPlainText() });
                if (response.Output.Elements.Count > 0)
                {
                    await WriteSessionOutputAsync(
                        session,
                        response.Output,
                        clientInput,
                        SelectOutputRenderer(session),
                        responseTiming,
                        cancellationToken);
                }

                if (response.Disconnect)
                {
                    await responseTiming.Output.FlushAsync(cancellationToken);
                    clientCancellation.Cancel();
                    return;
                }
            }

            await Task.Delay(100, cancellationToken);
        }
    }
    catch (IOException)
    {
        // The client disconnected while an inactivity response was being written.
    }
    catch (SocketException)
    {
        // The client disconnected while an inactivity response was being written.
    }
    catch (OperationCanceledException)
    {
        // The client session ended.
    }
}

static async Task PumpPendingOutputAsync(
    OpenTwSession session,
    ClientInputQueue clientInput,
    ClientResponseTiming responseTiming,
    CancellationToken cancellationToken)
{
    try
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            while (session.TryDequeuePendingOutput(out var output))
            {
                await WriteSessionOutputAsync(
                    session,
                    output,
                    clientInput,
                    SelectOutputRenderer(session),
                    responseTiming,
                    cancellationToken);
            }

            await Task.Delay(25, cancellationToken);
        }
    }
    catch (IOException)
    {
        // The client disconnected while a notification was being written.
    }
    catch (SocketException)
    {
        // The client disconnected while a notification was being written.
    }
    catch (OperationCanceledException)
    {
        // The client session ended.
    }
}

static IClientOutputRenderer SelectOutputRenderer(OpenTwSession session)
{
    return session.OutputRenderer;
}

static async Task WriteSessionOutputAsync(
    OpenTwSession session,
    TerminalOutput output,
    ClientInputQueue clientInput,
    IClientOutputRenderer renderer,
    ClientResponseTiming responseTiming,
    CancellationToken cancellationToken)
{
    if (PendingDisplayAbort.ShouldAbort(
        session.AbortDisplayOnKeysAll,
        ReadOnlySpan<byte>.Empty,
        clientInput.NextPendingInput))
    {
        output = output.AbortPendingDisplay(session.CurrentPrompt);
    }

    await WriteSemanticBytesAsync(
        renderer.Render(output),
        latencyMilliseconds: ClientResponseTiming.GetOutboundLatencyMilliseconds(session.LatencyMilliseconds),
        actionDelayMilliseconds: 0,
        commandReceivedTimestamp: 0,
        responseTiming,
        session.OutputBandwidthBitsPerSecond,
        cancellationToken);
}

static async Task<ActionDelayWriteResult> WriteSemanticBytesAsync(
    byte[] bytes,
    int latencyMilliseconds,
    int actionDelayMilliseconds,
    long commandReceivedTimestamp,
    ClientResponseTiming responseTiming,
    int outputBandwidthBitsPerSecond,
    CancellationToken cancellationToken,
    ClientInputQueue? clientInput = null,
    bool interruptActionDelayOnInput = false,
    bool abortActionDelayOnAllKeys = false)
{
    if (bytes.Length == 0)
    {
        return default;
    }

    var generatedTimestamp = Stopwatch.GetTimestamp();
    var delay = responseTiming.GetRemainingDelay(
        outboundLatencyMilliseconds: 0,
        actionDelayMilliseconds,
        commandReceivedTimestamp);
    ConsumedClientInput? consumedInput = null;
    if (delay > TimeSpan.Zero &&
        interruptActionDelayOnInput &&
        clientInput is not null)
    {
        consumedInput = await clientInput.WaitAndConsumeInputAsync(
            delay,
            abortActionDelayOnAllKeys,
            cancellationToken);
    }
    else if (delay > TimeSpan.Zero)
    {
        await Task.Delay(delay, cancellationToken);
    }

    await responseTiming.Output.EnqueueAsync(
        bytes, latencyMilliseconds, outputBandwidthBitsPerSecond,
        generatedTimestamp, cancellationToken);

    return consumedInput is ConsumedClientInput consumed
        ? new ActionDelayWriteResult(true, consumed.ReceivedTimestamp)
        : default;
}

static async Task WriteBytesAsync(
    Stream stream,
    byte[] bytes,
    SemaphoreSlim outputWriteLock,
    CancellationToken cancellationToken)
{
    await outputWriteLock.WaitAsync(cancellationToken);
    try
    {
        await stream.WriteAsync(bytes, cancellationToken);
    }
    finally
    {
        outputWriteLock.Release();
    }
}

static async Task WriteInputEchoAsync(
    string text,
    bool useCommunicationInputColor,
    string? inputEchoAnsiSequence,
    IClientOutputRenderer renderer,
    ClientResponseTiming responseTiming,
    int latencyMilliseconds,
    int outputBandwidthBitsPerSecond,
    CancellationToken cancellationToken)
{
    var color = useCommunicationInputColor ? "\u001b[0;33m" : inputEchoAnsiSequence;
    var bytes = color is not null
        ? renderer.Render(new TerminalOutputBuilder()
            .AppendAnsiSequence(color)
            .AppendPreformattedText(text)
            .AppendAnsiSequence("\u001b[0m")
            .ToOutput())
        : renderer.RenderText(text);
    await WriteSemanticBytesAsync(
        bytes,
        latencyMilliseconds: ClientResponseTiming.GetOutboundLatencyMilliseconds(latencyMilliseconds),
        actionDelayMilliseconds: 0,
        commandReceivedTimestamp: 0,
        responseTiming,
        outputBandwidthBitsPerSecond,
        cancellationToken);
}

static int ParsePort(string[] args)
{
    const int defaultPort = 2002;

    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--port" && i + 1 < args.Length && int.TryParse(args[i + 1], out var parsedPort))
        {
            return parsedPort;
        }

        if (args[i].StartsWith("--port=", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(args[i]["--port=".Length..], out parsedPort))
        {
            return parsedPort;
        }
    }

    return defaultPort;
}

static TimeSpan ParseInactivityWarningDelay(string[] args)
{
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--inactivity-warning-seconds" &&
            i + 1 < args.Length &&
            int.TryParse(args[i + 1], out var parsedSeconds) &&
            parsedSeconds > 0)
        {
            return TimeSpan.FromSeconds(parsedSeconds);
        }

        if (args[i].StartsWith("--inactivity-warning-seconds=", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(args[i]["--inactivity-warning-seconds=".Length..], out parsedSeconds) &&
            parsedSeconds > 0)
        {
            return TimeSpan.FromSeconds(parsedSeconds);
        }
    }

    var configuredSeconds = Environment.GetEnvironmentVariable("OPENTW_INACTIVITY_WARNING_SECONDS");
    return int.TryParse(configuredSeconds, out var environmentSeconds) && environmentSeconds > 0
        ? TimeSpan.FromSeconds(environmentSeconds)
        : OpenTwSession.DefaultInactivityWarningDelay;
}

static TimeSpan ParseActorSaveInterval(string[] args)
{
    const int defaultSeconds = 30;
    string? configuredValue = null;
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--actor-save-seconds" && i + 1 < args.Length)
        {
            configuredValue = args[i + 1];
            break;
        }

        if (args[i].StartsWith("--actor-save-seconds=", StringComparison.OrdinalIgnoreCase))
        {
            configuredValue = args[i]["--actor-save-seconds=".Length..];
            break;
        }
    }

    configuredValue ??= Environment.GetEnvironmentVariable("OPENTW_ACTOR_SAVE_SECONDS");
    return int.TryParse(configuredValue, out var seconds) && seconds > 0
        ? TimeSpan.FromSeconds(seconds)
        : TimeSpan.FromSeconds(defaultSeconds);
}

static int ParseMaximumSessions(string[] args)
{
    const int defaultMaximumSessions = 1_000;
    const int absoluteMaximumSessions = 10_000;

    string? configuredValue = null;
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--max-sessions" && i + 1 < args.Length)
        {
            configuredValue = args[i + 1];
            break;
        }

        if (args[i].StartsWith("--max-sessions=", StringComparison.OrdinalIgnoreCase))
        {
            configuredValue = args[i]["--max-sessions=".Length..];
            break;
        }
    }

    configuredValue ??= Environment.GetEnvironmentVariable("OPENTW_MAX_SESSIONS");
    if (configuredValue is null)
    {
        return defaultMaximumSessions;
    }

    if (!int.TryParse(configuredValue, out var parsedMaximumSessions) ||
        parsedMaximumSessions is < 1 or > absoluteMaximumSessions)
    {
        throw new ArgumentOutOfRangeException(
            nameof(args),
            $"Maximum sessions must be between 1 and {absoluteMaximumSessions:N0}.");
    }

    return parsedMaximumSessions;
}

static int ParseDailyLogLineLimit(string[] args)
{
    string? configuredValue = null;
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--daily-log-line-limit" && i + 1 < args.Length)
        {
            configuredValue = args[i + 1];
            break;
        }

        if (args[i].StartsWith("--daily-log-line-limit=", StringComparison.OrdinalIgnoreCase))
        {
            configuredValue = args[i]["--daily-log-line-limit=".Length..];
            break;
        }
    }

    configuredValue ??= Environment.GetEnvironmentVariable("OPENTW_DAILY_LOG_LINE_LIMIT");
    if (configuredValue is null)
    {
        return OpenTwGame.DefaultDailyLogLineLimit;
    }

    if (!int.TryParse(configuredValue, out var parsedLineLimit) ||
        parsedLineLimit is < 1 or > OpenTwGame.MaximumDailyLogLineLimit)
    {
        throw new ArgumentOutOfRangeException(
            nameof(args),
            $"Daily log line limit must be between 1 and {OpenTwGame.MaximumDailyLogLineLimit:N0}.");
    }

    return parsedLineLimit;
}

static int? ParseHealthPort(string[] args)
{
    string? configuredValue = null;
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--health-port" && i + 1 < args.Length)
        {
            configuredValue = args[i + 1];
            break;
        }

        if (args[i].StartsWith("--health-port=", StringComparison.OrdinalIgnoreCase))
        {
            configuredValue = args[i]["--health-port=".Length..];
            break;
        }
    }

    configuredValue ??= Environment.GetEnvironmentVariable("OPENTW_HEALTH_PORT");
    if (configuredValue is null)
    {
        return null;
    }

    if (!int.TryParse(configuredValue, out var parsedPort) ||
        parsedPort is < 1 or > IPEndPoint.MaxPort)
    {
        throw new ArgumentOutOfRangeException(
            nameof(args),
            $"Health port must be between 1 and {IPEndPoint.MaxPort}.");
    }

    return parsedPort;
}

static int? ParseAdminPort(string[] args)
{
    const int defaultPort = 2004;
    string? configuredValue = null;
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--admin-port" && i + 1 < args.Length)
        {
            configuredValue = args[i + 1];
            break;
        }

        if (args[i].StartsWith("--admin-port=", StringComparison.OrdinalIgnoreCase))
        {
            configuredValue = args[i]["--admin-port=".Length..];
            break;
        }
    }

    configuredValue ??= Environment.GetEnvironmentVariable("OPENTW_ADMIN_PORT");
    if (configuredValue is null)
    {
        return defaultPort;
    }

    if (!int.TryParse(configuredValue, out var parsedPort) ||
        parsedPort is < 1 or > IPEndPoint.MaxPort)
    {
        throw new ArgumentOutOfRangeException(
            nameof(args),
            $"Admin port must be between 1 and {IPEndPoint.MaxPort}.");
    }

    return parsedPort;
}

static int? ParseOptionalPort(string[] args, string optionName, string environmentName)
{
    var configuredValue = ParseOptionalAdminSetting(args, optionName, environmentName);
    if (configuredValue is null)
    {
        return null;
    }

    if (!int.TryParse(configuredValue, out var parsedPort) ||
        parsedPort is < 1 or > IPEndPoint.MaxPort)
    {
        throw new ArgumentOutOfRangeException(
            nameof(args),
            $"{optionName} must be between 1 and {IPEndPoint.MaxPort}.");
    }

    return parsedPort;
}

static ClientMapServiceOptions ParseClientMapServiceOptions(string[] args)
{
    ClientMapServiceOptions defaults = ClientMapServiceOptions.Default;
    return defaults with
    {
        TokenLifetime = TimeSpan.FromSeconds(ParseClientMapLong(
            args, "client-map-token-seconds", "OPENTW_CLIENT_MAP_TOKEN_SECONDS",
            (long)defaults.TokenLifetime.TotalSeconds, 1, 300)),
        MaximumTokens = checked((int)ParseClientMapLong(
            args, "client-map-max-tokens", "OPENTW_CLIENT_MAP_MAX_TOKENS",
            defaults.MaximumTokens, 1, 1_000_000)),
        IssuanceLimitPerMinute = checked((int)ParseClientMapLong(
            args, "client-map-issue-per-minute", "OPENTW_CLIENT_MAP_ISSUE_PER_MINUTE",
            defaults.IssuanceLimitPerMinute, 1, 10_000)),
        DownloadLimitPerMinute = checked((int)ParseClientMapLong(
            args, "client-map-downloads-per-minute", "OPENTW_CLIENT_MAP_DOWNLOADS_PER_MINUTE",
            defaults.DownloadLimitPerMinute, 1, 10_000)),
        MaximumConcurrentDownloads = checked((int)ParseClientMapLong(
            args, "client-map-max-downloads", "OPENTW_CLIENT_MAP_MAX_DOWNLOADS",
            defaults.MaximumConcurrentDownloads, 1, 1_000)),
        DownloadBytesPerSecond = ParseClientMapLong(
            args, "client-map-bytes-per-second", "OPENTW_CLIENT_MAP_BYTES_PER_SECOND",
            defaults.DownloadBytesPerSecond, 0, 1L * 1024 * 1024 * 1024),
        SupersededArtifactRetention = TimeSpan.FromSeconds(ParseClientMapLong(
            args, "client-map-artifact-retention-seconds", "OPENTW_CLIENT_MAP_ARTIFACT_RETENTION_SECONDS",
            (long)defaults.SupersededArtifactRetention.TotalSeconds, 0, 7 * 24 * 60 * 60)),
        MaintenanceInterval = TimeSpan.FromSeconds(ParseClientMapLong(
            args, "client-map-maintenance-seconds", "OPENTW_CLIENT_MAP_MAINTENANCE_SECONDS",
            (long)defaults.MaintenanceInterval.TotalSeconds, 1, 3600))
    };
}

static long ParseClientMapLong(
    string[] args,
    string optionName,
    string environmentName,
    long defaultValue,
    long minimum,
    long maximum)
{
    string? configured = ParseOptionalAdminSetting(args, optionName, environmentName);
    if (configured is null)
        return defaultValue;
    if (!long.TryParse(configured, out long parsed) || parsed < minimum || parsed > maximum)
    {
        throw new ArgumentOutOfRangeException(
            nameof(args),
            $"{optionName} must be between {minimum:N0} and {maximum:N0}.");
    }
    return parsed;
}

static string? ParseAdminToken(string[] args)
{
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--admin-token" && i + 1 < args.Length)
        {
            return args[i + 1];
        }

        if (args[i].StartsWith("--admin-token=", StringComparison.OrdinalIgnoreCase))
        {
            return args[i]["--admin-token=".Length..];
        }
    }

    return Environment.GetEnvironmentVariable("OPENTW_ADMIN_TOKEN");
}

static IPAddress ParseAdminBindAddress(string[] args)
{
    var value = ParseOptionalAdminSetting(args, "admin-bind-address", "OPENTW_ADMIN_BIND_ADDRESS");
    if (value is null) return IPAddress.Loopback;
    return IPAddress.TryParse(value, out var address) ? address
        : throw new ArgumentException("Admin bind address must be an IPv4 or IPv6 address.", nameof(args));
}

static string? ParseOptionalAdminSetting(
    string[] args,
    string optionName,
    string environmentName)
{
    var option = $"--{optionName}";
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == option && i + 1 < args.Length)
        {
            return RequireAdminCredential(args[i + 1], option);
        }

        var prefix = option + "=";
        if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return RequireAdminCredential(args[i][prefix.Length..], option);
        }
    }

    var configuredValue = Environment.GetEnvironmentVariable(environmentName);
    return configuredValue is null
        ? null
        : RequireAdminCredential(configuredValue, environmentName);
}

static string ParseAdminCredential(
    string[] args,
    string optionName,
    string environmentName,
    string defaultValue)
{
    var option = $"--{optionName}";
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == option && i + 1 < args.Length)
        {
            return RequireAdminCredential(args[i + 1], option);
        }

        var prefix = option + "=";
        if (args[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return RequireAdminCredential(args[i][prefix.Length..], option);
        }
    }

    var configuredValue = Environment.GetEnvironmentVariable(environmentName);
    return configuredValue is null
        ? defaultValue
        : RequireAdminCredential(configuredValue, environmentName);
}

static string RequireAdminCredential(string value, string source)
{
    if (string.IsNullOrWhiteSpace(value))
    {
        throw new ArgumentException($"{source} cannot be empty.");
    }

    return value;
}

static string ParseStatePath(string[] args)
{
    for (var i = 0; i < args.Length; i++)
    {
        if (args[i] == "--state-file" && i + 1 < args.Length)
        {
            return args[i + 1];
        }

        if (args[i].StartsWith("--state-file=", StringComparison.OrdinalIgnoreCase))
        {
            return args[i]["--state-file=".Length..];
        }
    }

    var configuredPath = Environment.GetEnvironmentVariable("OPENTW_STATE_FILE");
    if (!string.IsNullOrWhiteSpace(configuredPath))
    {
        return configuredPath;
    }

    return Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".opentw",
        "state.json");
}

static HashSet<string> ParseDisabledAlienActorGames(string[] args)
{
    var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    for (var index = 0; index < args.Length; index++)
    {
        string? key = null;
        if (args[index].Equals("--disable-aliens-game", StringComparison.OrdinalIgnoreCase) &&
            index + 1 < args.Length)
        {
            key = args[++index];
        }
        else if (args[index].StartsWith("--disable-aliens-game=", StringComparison.OrdinalIgnoreCase))
        {
            key = args[index]["--disable-aliens-game=".Length..];
        }

        if (!string.IsNullOrWhiteSpace(key))
        {
            keys.Add(key.Trim());
        }
    }

    return keys;
}

internal static class TelnetNegotiation
{
    public static readonly byte[] ProtocolProbe = [0];

    private static readonly byte[] ServerOptions =
    [
        255, 253, 246, // IAC DO 246
        255, 251, 0,   // IAC WILL BINARY
        255, 253, 0,   // IAC DO BINARY
        255, 251, 1,   // IAC WILL ECHO
        255, 251, 3,   // IAC WILL SUPPRESS-GO-AHEAD
        255, 252, 5,   // IAC WONT STATUS
        255, 254, 24,  // IAC DONT TERMINAL-TYPE
        255, 254, 31,  // IAC DONT NAWS
        255, 254, 32,  // IAC DONT TERMINAL-SPEED
        255, 254, 33,  // IAC DONT REMOTE-FLOW-CONTROL
        255, 254, 34,  // IAC DONT LINEMODE
        255, 252, 39,  // IAC WONT NEW-ENVIRON
        255, 254, 39,  // IAC DONT NEW-ENVIRON
        255, 252, 36,  // IAC WONT ENVIRON
        255, 254, 36   // IAC DONT ENVIRON
    ];

    public static byte[] ComposeLoginPacket(string loginText)
    {
        var text = Encoding.Latin1.GetBytes(loginText);
        var packet = new byte[ServerOptions.Length + text.Length];
        ServerOptions.CopyTo(packet, 0);
        text.CopyTo(packet, ServerOptions.Length);
        return packet;
    }
}

internal readonly record struct SubmittedResponseWriteResult(
    bool QueuedBytes,
    bool ActionDelayInterrupted,
    long ConsumedInputTimestamp);

internal readonly record struct ActionDelayWriteResult(
    bool ActionDelayInterrupted,
    long ConsumedInputTimestamp);

internal sealed class ClientResponseTiming(ClientOutputQueue output)
{
    private long _inboundTransmissionReadyTimestamp;

    public ClientOutputQueue Output { get; } = output;

    public async Task WaitForInboundBlockAsync(
        int latencyMilliseconds,
        int bandwidthBitsPerSecond,
        int byteCount,
        long blockReceivedTimestamp,
        CancellationToken cancellationToken)
    {
        var inboundLatency = latencyMilliseconds / 2;
        var now = Stopwatch.GetTimestamp();
        var latencyReady = AddMilliseconds(blockReceivedTimestamp, inboundLatency);
        var transmissionStart = Math.Max(now, _inboundTransmissionReadyTimestamp);
        var transmissionReady = AddMilliseconds(
            transmissionStart,
            ConnectionEmulationMath.GetTransmissionMilliseconds(
                byteCount,
                bandwidthBitsPerSecond));
        _inboundTransmissionReadyTimestamp = transmissionReady;
        var remaining = RemainingMilliseconds(
            Math.Max(latencyReady, transmissionReady),
            now);
        if (remaining > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(remaining), cancellationToken);
        }
    }

    public static int GetOutboundLatencyMilliseconds(int latencyMilliseconds)
    {
        return Math.Max(0, latencyMilliseconds) - Math.Max(0, latencyMilliseconds) / 2;
    }

    public TimeSpan GetRemainingDelay(
        int outboundLatencyMilliseconds,
        int actionDelayMilliseconds,
        long commandReceivedTimestamp)
    {
        var now = Stopwatch.GetTimestamp();
        var latencyReady = AddMilliseconds(now, outboundLatencyMilliseconds);
        var actionReady = AddMilliseconds(commandReceivedTimestamp, actionDelayMilliseconds);
        var remaining = RemainingMilliseconds(Math.Max(latencyReady, actionReady), now);
        return remaining <= 0
            ? TimeSpan.Zero
            : TimeSpan.FromMilliseconds(remaining);
    }

    private static long AddMilliseconds(long timestamp, double milliseconds)
    {
        if (timestamp <= 0 || milliseconds <= 0)
        {
            return timestamp;
        }

        var ticks = (long)Math.Ceiling(milliseconds * Stopwatch.Frequency / 1_000d);
        return timestamp > long.MaxValue - ticks ? long.MaxValue : timestamp + ticks;
    }

    private static double RemainingMilliseconds(long readyTimestamp, long nowTimestamp)
    {
        if (readyTimestamp <= nowTimestamp)
        {
            return 0;
        }

        return (readyTimestamp - nowTimestamp) * 1_000d / Stopwatch.Frequency;
    }
}
