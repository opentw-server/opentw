using System.Collections.Concurrent;
using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTW.Core;
using OpenTW.Data;

namespace OpenTW.Server;

internal sealed record AdminOperationOptions(
    AdminOperationTiming Timing = AdminOperationTiming.Now,
    DateTimeOffset? NotBeforeUtc = null,
    bool DisconnectTargetSessions = false);

internal sealed record AdminCreateOperationRequest(
    AdminGameConfiguration Configuration,
    AdminOperationOptions? Options = null);

internal sealed record AdminGameLaunchSettings(
    DateTimeOffset? GameOpeningAtUtc = null,
    int TruceDurationMinutes = 0,
    bool AllowLimpetMinesDuringTruce = true)
{
    public GameplayRuleSettings ApplyTo(GameplayRuleSettings rules, DateTimeOffset now) =>
        rules.UpgradeToCurrent() with
        {
            GameOpeningAtUtc = GameOpeningAtUtc ?? now,
            TruceDurationMinutes = TruceDurationMinutes,
            AllowLimpetMinesDuringTruce = AllowLimpetMinesDuringTruce,
            ClosedGame = false,
            AccessSchedule = GameAccessSchedule.Default
        };

    public void Validate() => ApplyTo(GameplayRuleSettings.Default, DateTimeOffset.UtcNow).Validate();
}

internal sealed record AdminRebangOperationRequest(
    AdminGameConfiguration Configuration,
    string Confirmation,
    string ConfirmName,
    AdminOperationOptions? Options = null);

internal sealed record AdminOperationScheduleUpdate(DateTimeOffset NotBeforeUtc);

internal sealed record AdminStartOverOperationRequest(
    string Confirmation,
    string ConfirmName,
    AdminOperationOptions? Options = null);

internal sealed record AdminRemoveGameOperationRequest(
    string Confirmation,
    string ConfirmName,
    AdminOperationOptions? Options = null);

internal sealed record AdminImportOperationPayload(
    string StagedPath,
    string? Key,
    string? Name,
    bool Replace,
    string? Confirmation,
    string? ConfirmName,
    AdminOperationOptions Options);

internal sealed class AdminOperationService : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly AdminControlStore _store;
    private readonly RuntimeGameAdministration _administration;
    private readonly AdminSessionRegistry _sessions;
    private readonly GameStateSaveCoordinator _saveCoordinator;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _operationCancellations = [];
    private readonly Task _worker;

    public AdminOperationService(
        AdminControlStore store,
        RuntimeGameAdministration administration,
        AdminSessionRegistry sessions,
        GameStateSaveCoordinator saveCoordinator,
        TimeProvider? timeProvider = null)
    {
        _store = store;
        _administration = administration;
        _sessions = sessions;
        _saveCoordinator = saveCoordinator;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _worker = RunAsync(_shutdown.Token);
    }

    public IReadOnlyList<AdminOperationRecord> List(int limit = 200) =>
        _store.GetOperations(limit);

    public AdminOperationRecord Get(string id) => _store.GetOperation(id);

    public Task<AdminOperationRecord> EnqueueCreateAsync(
        AdminCreateOperationRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RuntimeGameAdministration.ValidateConfiguration(request.Configuration);
        if (GameExists(request.Configuration.Key))
        {
            throw new InvalidOperationException(
                $"Game key '{request.Configuration.Key}' already exists.");
        }
        return EnqueueAsync(
            AdminOperationKind.Create,
            request.Configuration.Key,
            actor,
            request.Options ?? new AdminOperationOptions(),
            request,
            cancellationToken);
    }

    public Task<AdminOperationRecord> EnqueueRebangAsync(
        string key,
        AdminRebangOperationRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RuntimeGameAdministration.ValidateConfiguration(request.Configuration);
        if (!key.Equals(request.Configuration.Key, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "The route key and rebang configuration key must match.");
        }
        var universeId = ConfirmGameIdentity(key, request.Confirmation, request.ConfirmName);
        return EnqueueAsync(
            AdminOperationKind.Rebang,
            key,
            actor,
            request.Options ?? new AdminOperationOptions(),
            request,
            cancellationToken, targetUniverseId: universeId);
    }

    public Task<AdminOperationRecord> EnqueueStartOverAsync(
        string key,
        AdminStartOverOperationRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var universeId = ConfirmGameIdentity(key, request.Confirmation, request.ConfirmName);
        return EnqueueAsync(
            AdminOperationKind.StartOver,
            key,
            actor,
            request.Options ?? new AdminOperationOptions(),
            request,
            cancellationToken, targetUniverseId: universeId);
    }

    public Task<AdminOperationRecord> EnqueueRemoveAsync(
        string key,
        AdminRemoveGameOperationRequest request,
        string actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var universeId = ConfirmGameIdentity(key, request.Confirmation, request.ConfirmName);
        return EnqueueAsync(
            AdminOperationKind.Remove,
            key,
            actor,
            request.Options ?? new AdminOperationOptions(),
            request,
            cancellationToken, targetUniverseId: universeId);
    }

    public object Preflight(string key)
    {
        var game = _administration.GetForExport(key);
        game.GenerationSettings?.Validate();
        game.GameplayRules.Validate();
        game.RefitPrices.Validate();
        return new
        {
            key = game.Key,
            name = game.Name,
            onlineSessions = _sessions.CountForGame(key),
            configurationValid = true,
            persistenceReady = true,
            estimatedSectors = game.GenerationSettings?.SectorCount ?? game.SectorCount,
            protection = "A verified target-game snapshot is created before the point of no return.",
            canRunNow = _sessions.CountForGame(key) == 0
        };
    }

    public async Task<AdminOperationRecord> EnqueueImportAsync(
        Stream input,
        string? key,
        string? name,
        bool replace,
        string? confirmation,
        string? confirmName,
        AdminOperationOptions options,
        string actor,
        CancellationToken cancellationToken)
    {
        ValidateOptions(options);
        Guid? universeId = null;
        if (replace)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            universeId = ConfirmGameIdentity(key, confirmation ?? string.Empty, confirmName ?? string.Empty);
        }
        else if (key is not null && GameExists(key))
        {
            throw new InvalidOperationException(
                $"Game key '{key}' already exists; choose replacement import explicitly.");
        }
        var id = Guid.NewGuid().ToString("N");
        var stagingDirectory = _store.GameplayStatePath + ".admin-files";
        Directory.CreateDirectory(stagingDirectory);
        var stagedPath = System.IO.Path.Combine(stagingDirectory, id + ".upload");
        var fileOptions = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 64 * 1024,
            Options = FileOptions.Asynchronous | FileOptions.WriteThrough
        };
        if (!OperatingSystem.IsWindows()) fileOptions.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            await using (var output = new FileStream(stagedPath, fileOptions))
            {
                await CopyImportAsync(input, output, OpenTwGamePackageCodec.MaximumInputBytes, cancellationToken);
                await output.FlushAsync(cancellationToken);
                output.Flush(flushToDisk: true);
            }
            var payload = new AdminImportOperationPayload(
                stagedPath, key, name, replace, confirmation, confirmName, options);
            return await EnqueueAsync(AdminOperationKind.Import, key, actor, options, payload,
                cancellationToken, id, universeId);
        }
        catch
        {
            if (!_store.ContainsOperation(id))
            {
                try { File.Delete(stagedPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            throw;
        }
    }

    internal static async Task CopyImportAsync(Stream input, Stream output, long maximumBytes,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long total = 0;
            while (true)
            {
                var remaining = maximumBytes - total;
                var length = remaining >= buffer.Length ? buffer.Length : (int)(remaining + 1);
                var read = await input.ReadAsync(buffer.AsMemory(0, length), cancellationToken);
                if (read == 0) return;
                if (read > remaining)
                    throw new InvalidDataException($"Import exceeds the {maximumBytes:N0}-byte input limit.");
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                total += read;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    public async Task<AdminOperationRecord> CancelAsync(
        string id,
        string actor,
        CancellationToken cancellationToken)
    {
        var revised = await _store.CancelOperationAsync(id, actor, _timeProvider.GetUtcNow(), cancellationToken);
        try { _operationCancellations.GetValueOrDefault(id)?.Cancel(); }
        catch (ObjectDisposedException) { /* The operation already observed its persisted cancellation. */ }
        await _administration.PublishSystemEventAsync(
            "operation.canceled",
            revised.GameKey,
            revised,
            cancellationToken);
        Signal();
        return revised;
    }

    public async Task<AdminOperationRecord> RescheduleRebangAsync(
        string id,
        AdminOperationScheduleUpdate request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var current = _store.GetOperation(id);
        if (current.Kind != AdminOperationKind.Rebang)
        {
            throw new InvalidOperationException(
                $"Operation '{id}' is not a rebang operation.");
        }
        if (current.Status is not (AdminOperationStatus.Queued or
            AdminOperationStatus.WaitingForSchedule) ||
            !current.CanCancel || current.PointOfNoReturn)
        {
            throw new InvalidOperationException(
                $"Operation '{id}' can no longer be rescheduled because it reached {current.Status}.");
        }
        if (request.NotBeforeUtc <= _timeProvider.GetUtcNow())
        {
            throw new ArgumentException("A scheduled rebang must be set for a future date and time.");
        }

        var revised = await _store.UpdateOperationAsync(
            id,
            operation =>
            {
                if (operation.Status is not (AdminOperationStatus.Queued or AdminOperationStatus.WaitingForSchedule) ||
                    !operation.CanCancel || operation.PointOfNoReturn)
                    throw new InvalidOperationException(
                        $"Operation '{id}' can no longer be rescheduled because it reached {operation.Status}.");
                return operation with
                {
                    Status = AdminOperationStatus.WaitingForSchedule,
                    ProgressPercent = 5,
                    StatusMessage = $"Waiting until {request.NotBeforeUtc:u}",
                    UpdatedAtUtc = _timeProvider.GetUtcNow(),
                    Timing = AdminOperationTiming.MaintenanceWindow,
                    NotBeforeUtc = request.NotBeforeUtc,
                    CanCancel = true,
                    PointOfNoReturn = false,
                    Error = null
                };
            },
            cancellationToken);
        await _administration.PublishSystemEventAsync(
            "operation.rescheduled",
            revised.GameKey,
            revised,
            cancellationToken);
        Signal();
        return revised;
    }

    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        Signal();
        try
        {
            await _worker;
        }
        catch (OperationCanceledException)
        {
            // Expected during server shutdown.
        }
        foreach (var cancellation in _operationCancellations.Values)
        {
            cancellation.Cancel();
            cancellation.Dispose();
        }
        _signal.Dispose();
        _shutdown.Dispose();
    }

    private async Task<AdminOperationRecord> EnqueueAsync(
        AdminOperationKind kind,
        string? key,
        string actor,
        AdminOperationOptions options,
        object request,
        CancellationToken cancellationToken,
        string? operationId = null,
        Guid? targetUniverseId = null)
    {
        ValidateOptions(options);
        var now = _timeProvider.GetUtcNow();
        var scheduled = options.Timing == AdminOperationTiming.MaintenanceWindow &&
            options.NotBeforeUtc is { } notBefore && now < notBefore;
        var operation = new AdminOperationRecord(
            operationId ?? Guid.NewGuid().ToString("N"),
            kind,
            key,
            actor,
            scheduled ? AdminOperationStatus.WaitingForSchedule : AdminOperationStatus.Queued,
            scheduled ? 5 : 0,
            scheduled ? $"Waiting until {options.NotBeforeUtc!.Value:u}" : "Queued",
            now,
            now,
            options.Timing,
            options.NotBeforeUtc,
            options.DisconnectTargetSessions,
            true,
            false,
            JsonSerializer.SerializeToElement(request, JsonOptions),
            TargetUniverseId: targetUniverseId);
        var started = await _store.AddOperationAsync(operation, cancellationToken);
        _administration.Publish(started);
        Signal();
        return operation;
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await RetryControlWriteAsync(_administration.RecoverPendingAdministrationAsync, cancellationToken);
        await RecoverInterruptedOperationsAsync(cancellationToken);
        while (!cancellationToken.IsCancellationRequested)
        {
            await RetryControlWriteAsync(_administration.RecoverPendingAdministrationAsync, cancellationToken);
            var now = _timeProvider.GetUtcNow();
            var pending = _store.GetPendingOperations();
            var next = pending.FirstOrDefault(operation =>
                (operation.Timing != AdminOperationTiming.MaintenanceWindow ||
                    operation.NotBeforeUtc is null || operation.NotBeforeUtc <= now) &&
                (operation.Status != AdminOperationStatus.WaitingForSessions ||
                    operation.DisconnectTargetSessions ||
                    operation.GameKey is null || _sessions.CountForGame(operation.GameKey) == 0));
            if (next is null)
            {
                if (pending.Count == 0)
                {
                    await _signal.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                }
                else
                {
                    var scheduledWait = pending
                        .Where(operation => operation.NotBeforeUtc is not null)
                        .Select(operation => (operation.NotBeforeUtc!.Value - now).TotalMilliseconds)
                        .DefaultIfEmpty(60_000)
                        .Min();
                    var sessionWait = pending.Any(operation => operation.Status == AdminOperationStatus.WaitingForSessions)
                        ? 250 : 60_000;
                    var waitMilliseconds = Math.Clamp(
                        Math.Min(scheduledWait, sessionWait),
                        50,
                        5_000);
                    await _signal.WaitAsync(
                        TimeSpan.FromMilliseconds(waitMilliseconds),
                        cancellationToken);
                }
                continue;
            }

            try
            {
                await ExecuteAsync(next, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Server shutdown preserves the current nonterminal status so
                // recovery can safely resume or reconcile the operation.
                break;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Per-operation cancellation already persisted by CancelAsync.
            }
            catch (Exception exception)
            {
                await RetryControlWriteAsync(
                    token => FailAsync(next.Id, exception, token), cancellationToken);
            }
        }
    }

    private static async Task RetryControlWriteAsync(
        Func<CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await write(cancellationToken);
                return;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Retry bookkeeping, never the operation that may already have
                // crossed its destructive boundary. Shutdown preserves recovery state.
                Console.Error.WriteLine($"OpenTW administration persistence retry: {error.Message}");
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            }
        }
    }

    private async Task ExecuteAsync(
        AdminOperationRecord operation,
        CancellationToken shutdownToken)
    {
        operation = _store.GetOperation(operation.Id);
        if (operation.Timing == AdminOperationTiming.MaintenanceWindow &&
            operation.NotBeforeUtc is { } notBefore && _timeProvider.GetUtcNow() < notBefore)
        {
            await UpdateAsync(
                operation.Id,
                AdminOperationStatus.WaitingForSchedule,
                5,
                $"Waiting until {notBefore:u}",
                "operation.progress",
                canCancel: true,
                pointOfNoReturn: false,
                shutdownToken);
            await Task.Delay(
                TimeSpan.FromMilliseconds(Math.Min(
                    1_000,
                    Math.Max(50, (notBefore - _timeProvider.GetUtcNow()).TotalMilliseconds))),
                shutdownToken);
            return;
        }

        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
        _operationCancellations[operation.Id] = operationCancellation;
        try
        {
            if (operation.Kind == AdminOperationKind.Create)
            {
                await ExecuteCreateAsync(operation, operationCancellation.Token);
                return;
            }

            OpenTwGame? preparedImport = null;
            if (operation.GameKey is null && operation.Kind == AdminOperationKind.Import)
                preparedImport = await ReadStagedImportAsync(operation, operationCancellation.Token);
            var key = operation.GameKey ?? preparedImport?.Key
                ?? throw new InvalidDataException("The operation has no target game key.");
            if (operation.GameKey is null)
            {
                operation = await _store.UpdateOperationAsync(operation.Id, current => current with { GameKey = key },
                    operationCancellation.Token);
            }
            ValidateTargetUniverse(operation);
            await UpdateAsync(
                operation.Id,
                AdminOperationStatus.WaitingForSessions,
                10,
                "Waiting for target-game sessions to drain",
                "operation.progress",
                canCancel: true,
                pointOfNoReturn: false,
                operationCancellation.Token);

            if (!operation.DisconnectTargetSessions && _sessions.CountForGame(key) > 0) return;

            using var maintenance = _sessions.BeginGameMaintenance(key);
            ValidateTargetUniverse(operation);
            // An admission may have won just before the maintenance lease.
            if (!operation.DisconnectTargetSessions && _sessions.CountForGame(key) > 0) return;
            await _sessions.WaitForGameToEmptyAsync(
                key,
                operation.DisconnectTargetSessions,
                operationCancellation.Token);
            EnsureNotCanceled(operation.Id);
            var protection = await CreateProtectionArtifactAsync(
                operation,
                operationCancellation.Token);
            await UpdateAsync(
                operation.Id,
                AdminOperationStatus.Validating,
                40,
                "Validating operation input and protected snapshot",
                "operation.progress",
                canCancel: true,
                pointOfNoReturn: false,
                operationCancellation.Token,
                protection.Path,
                protection.Sha256);
            EnsureNotCanceled(operation.Id);
            await UpdateAsync(
                operation.Id,
                AdminOperationStatus.Generating,
                55,
                operation.Kind switch
                {
                    AdminOperationKind.Import => "Importing configuration and generating universe",
                    AdminOperationKind.Remove => "Removing game slot from the active server",
                    _ => "Generating replacement universe"
                },
                "operation.progress",
                canCancel: false,
                pointOfNoReturn: true,
                operationCancellation.Token);
            await UpdateAsync(
                operation.Id,
                AdminOperationStatus.Generating,
                65,
                operation.Kind == AdminOperationKind.Remove
                    ? "Removing and durably saving the game-slot roster"
                    : "Generating, applying, and saving the replacement universe",
                "operation.progress",
                canCancel: false,
                pointOfNoReturn: true,
                operationCancellation.Token);

            string resultKey;
            switch (operation.Kind)
            {
                case AdminOperationKind.Rebang:
                    {
                        var request = operation.Request.Deserialize<AdminRebangOperationRequest>(JsonOptions)
                            ?? throw new InvalidDataException("The rebang request is invalid.");
                        var summary = await _administration.RebangAsync(
                            key,
                            request.Configuration,
                            request.Confirmation,
                            operationCancellation.Token,
                            operation.Actor,
                            operation.Id,
                            requireGameMaintenance: false);
                        resultKey = summary.Key;
                        break;
                    }
                case AdminOperationKind.StartOver:
                    {
                        var request = operation.Request.Deserialize<AdminStartOverOperationRequest>(JsonOptions)
                            ?? throw new InvalidDataException("The start-over request is invalid.");
                        var summary = await _administration.ResetAsync(
                            key,
                            request.Confirmation,
                            operationCancellation.Token,
                            operation.Actor,
                            operation.Id,
                            requireGameMaintenance: false);
                        resultKey = summary.Key;
                        break;
                    }
                case AdminOperationKind.Remove:
                    {
                        var request = operation.Request.Deserialize<AdminRemoveGameOperationRequest>(JsonOptions)
                            ?? throw new InvalidDataException("The remove-game request is invalid.");
                        var summary = await _administration.RemoveAsync(
                            key,
                            request.Confirmation,
                            operationCancellation.Token,
                            operation.Actor,
                            operation.Id,
                            requireGameMaintenance: false);
                        resultKey = summary.Key;
                        break;
                    }
                case AdminOperationKind.Import:
                    resultKey = await ExecuteImportMutationAsync(operation, preparedImport, operationCancellation.Token);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Operation kind {operation.Kind} is not a destructive game operation.");
            }
            await CompleteAsync(operation.Id, resultKey, operationCancellation.Token);
        }
        finally
        {
            _operationCancellations.TryRemove(operation.Id, out _);
        }
    }

    private async Task ExecuteCreateAsync(
        AdminOperationRecord operation,
        CancellationToken cancellationToken)
    {
        EnsureNotCanceled(operation.Id);
        await UpdateAsync(
            operation.Id,
            AdminOperationStatus.Validating,
            20,
            "Validating new game configuration",
            "operation.progress",
            true,
            false,
            cancellationToken);
        var request = operation.Request.Deserialize<AdminCreateOperationRequest>(JsonOptions)
            ?? throw new InvalidDataException("The create request is invalid.");
        request.Configuration.GenerationSettings.Validate();
        request.Configuration.GameplayRules.Validate();
        EnsureNotCanceled(operation.Id);
        await UpdateAsync(
            operation.Id,
            AdminOperationStatus.Generating,
            50,
            "Generating new universe",
            "operation.progress",
            false,
            true,
            cancellationToken);
        await UpdateAsync(
            operation.Id,
            AdminOperationStatus.Generating,
            65,
            "Generating, applying, and saving the new universe",
            "operation.progress",
            false,
            true,
            cancellationToken);
        var summary = await _administration.CreateAsync(
            request.Configuration,
            cancellationToken,
            operation.Actor,
            operation.Id);
        await CompleteAsync(operation.Id, summary.Key, cancellationToken);
    }

    private async Task<string> ExecuteImportMutationAsync(
        AdminOperationRecord operation, OpenTwGame? preparedImport,
        CancellationToken cancellationToken)
    {
        var imported = preparedImport ?? await ReadStagedImportAsync(operation, cancellationToken);
        var request = operation.Request.Deserialize<AdminImportOperationPayload>(JsonOptions)!;
        if (!imported.Key.Equals(operation.GameKey, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The staged import does not match its admitted game key.");
        var summary = await _administration.ImportAsync(
            imported, request.Replace, request.Confirmation, cancellationToken, operation.Actor, operation.Id,
            requireGameMaintenance: false);
        return summary.Key;
    }

    private static async Task<OpenTwGame> ReadStagedImportAsync(
        AdminOperationRecord operation, CancellationToken cancellationToken)
    {
        var request = operation.Request.Deserialize<AdminImportOperationPayload>(JsonOptions)
            ?? throw new InvalidDataException("The import operation request is invalid.");
        await using var input = File.OpenRead(request.StagedPath);
        return await OpenTwGamePackageCodec.ReadImportAsync(input, request.Key, request.Name,
            cancellationToken: cancellationToken);
    }

    private async Task<(string? Path, string? Sha256)> CreateProtectionArtifactAsync(
        AdminOperationRecord operation,
        CancellationToken cancellationToken)
    {
        var key = operation.GameKey ?? throw new InvalidDataException("The operation has no target game key.");
        if (operation.Kind == AdminOperationKind.Import && !_administration.ContainsGame(key))
        {
            // A new slot has no prior game to protect; never substitute a server backup.
            return (null, null);
        }
        await UpdateAsync(
            operation.Id,
            AdminOperationStatus.Snapshotting,
            25,
            $"Protecting the current snapshot of game {key}",
            "operation.progress",
            true,
            false,
            cancellationToken);
        var backupDirectory = _store.GameplayStatePath + ".admin-backups";
        Directory.CreateDirectory(backupDirectory);
        var backupPath = System.IO.Path.Combine(backupDirectory, operation.Id + ".game.json");
        if (File.Exists(backupPath))
        {
            try
            {
                await using var existing = File.OpenRead(backupPath);
                await ValidateProtectionArtifactAsync(existing, key, operation.TargetUniverseId, cancellationToken);
            }
            catch (Exception error) when (error is JsonException or InvalidDataException)
            {
                backupPath = System.IO.Path.Combine(
                    backupDirectory,
                    operation.Id + ".classic-" + Guid.NewGuid().ToString("N") + ".game.json");
            }
        }
        if (!File.Exists(backupPath))
        {
            await _saveCoordinator.WriteGameSnapshotAsync(backupPath, key, cancellationToken);
        }
        await using var validationStream = File.OpenRead(backupPath);
        await ValidateProtectionArtifactAsync(validationStream, key, operation.TargetUniverseId, cancellationToken);
        await using var hashStream = File.OpenRead(backupPath);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(hashStream, cancellationToken))
            .ToLowerInvariant();
        return (backupPath, hash);
    }

    private static async Task<string> ValidateProtectionArtifactAsync(Stream stream, string key,
        Guid? universeId, CancellationToken token)
    {
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("SchemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number ||
            !schema.TryGetInt32(out var version) ||
            version != JsonGameStateStore.CurrentServerSnapshotSchemaVersion ||
            !root.TryGetProperty("Games", out var games) || games.ValueKind != JsonValueKind.Array ||
            games.GetArrayLength() != 1 || games[0].ValueKind != JsonValueKind.Object ||
            !games[0].TryGetProperty("Key", out var gameKey) || gameKey.ValueKind != JsonValueKind.String ||
            !key.Equals(gameKey.GetString(), StringComparison.OrdinalIgnoreCase) ||
            (universeId is { } expected &&
                (!games[0].TryGetProperty("UniverseId", out var identity) ||
                    identity.ValueKind != JsonValueKind.String ||
                    !identity.TryGetGuid(out var actual) || actual != expected)))
        {
            throw new InvalidDataException("Protection artifact must contain only the target universe.");
        }
        return games[0].GetProperty("Name").GetString() ?? key;
    }

    private async Task CompleteAsync(
        string id,
        string resultKey,
        CancellationToken cancellationToken)
    {
        var revised = await _store.UpdateOperationAsync(
            id,
            operation => operation with
            {
                Status = AdminOperationStatus.Completed,
                ProgressPercent = 100,
                StatusMessage = "Completed",
                UpdatedAtUtc = _timeProvider.GetUtcNow(),
                CanCancel = false,
                PointOfNoReturn = true,
                ResultGameKey = resultKey,
                Error = null
            },
            cancellationToken);
        await _administration.PublishSystemEventAsync(
            "operation.completed",
            revised.GameKey ?? resultKey,
            revised,
            cancellationToken);
    }

    private async Task FailAsync(
        string id,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var operationAtFailure = _store.GetOperation(id);
        if (_store.WasOperationSuccessful(id) ||
            ((exception is IOException or UnauthorizedAccessException) &&
                operationAtFailure.Request.ValueKind == JsonValueKind.Object &&
                await ReconcileRosterAsync(operationAtFailure, cancellationToken)))
        {
            var completed = _store.GetOperation(id);
            await CompleteAsync(id, completed.ResultGameKey ?? completed.GameKey ?? string.Empty,
                cancellationToken);
            return;
        }
        var revised = await _store.UpdateOperationAsync(
            id,
            operation => IsTerminal(operation.Status) ? operation : operation with
            {
                Status = AdminOperationStatus.Failed,
                StatusMessage = "Failed",
                UpdatedAtUtc = _timeProvider.GetUtcNow(),
                CanCancel = false,
                Error = exception.Message
            },
            cancellationToken);
        if (revised.Status != AdminOperationStatus.Failed) return;
        await _store.RecordFailureAsync(
            revised.Actor,
            "operation." + revised.Kind.ToString().ToLowerInvariant(),
            revised.GameKey,
            exception.Message,
            revised.Id,
            cancellationToken);
        await _administration.PublishSystemEventAsync(
            "operation.failed",
            revised.GameKey,
            revised,
            cancellationToken);
    }

    private async Task<AdminOperationRecord> UpdateAsync(
        string id,
        AdminOperationStatus status,
        int progress,
        string message,
        string eventType,
        bool canCancel,
        bool pointOfNoReturn,
        CancellationToken cancellationToken,
        string? protectionPath = null,
        string? protectionSha256 = null)
    {
        var revised = await _store.UpdateOperationAsync(
            id,
            operation => operation with
            {
                Status = status,
                ProgressPercent = progress,
                StatusMessage = message,
                UpdatedAtUtc = _timeProvider.GetUtcNow(),
                CanCancel = canCancel,
                PointOfNoReturn = pointOfNoReturn,
                ProtectionArtifactPath = protectionPath ?? operation.ProtectionArtifactPath,
                ProtectionArtifactSha256 = protectionSha256 ?? operation.ProtectionArtifactSha256
            },
            cancellationToken);
        await _administration.PublishSystemEventAsync(
            eventType,
            revised.GameKey,
            revised,
            cancellationToken);
        return revised;
    }

    private async Task RecoverInterruptedOperationsAsync(CancellationToken cancellationToken)
    {
        foreach (var operation in _store.GetPendingOperations())
        {
            bool completed;
            try
            {
                completed = _store.WasOperationSuccessful(operation.Id);
                if (!completed)
                {
                    await RetryControlWriteAsync(async token =>
                        completed = await ReconcileRosterAsync(operation, token), cancellationToken);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                JsonException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                await RetryControlWriteAsync(token => FailAsync(operation.Id, error, token), cancellationToken);
                continue;
            }
            if (completed)
            {
                await RetryControlWriteAsync(token => CompleteAsync(
                    operation.Id, operation.GameKey ?? string.Empty, token), cancellationToken);
                continue;
            }
            await RetryControlWriteAsync(token => _store.UpdateOperationAsync(
                operation.Id,
                current => current with
                {
                    Status = current.Timing == AdminOperationTiming.MaintenanceWindow &&
                        current.NotBeforeUtc is { } notBefore &&
                        _timeProvider.GetUtcNow() < notBefore
                            ? AdminOperationStatus.WaitingForSchedule
                            : AdminOperationStatus.Queued,
                    ProgressPercent = current.Timing == AdminOperationTiming.MaintenanceWindow &&
                        current.NotBeforeUtc is { } scheduledAt &&
                        _timeProvider.GetUtcNow() < scheduledAt ? 5 : 0,
                    StatusMessage = current.Timing == AdminOperationTiming.MaintenanceWindow &&
                        current.NotBeforeUtc is { } resumeAt &&
                        _timeProvider.GetUtcNow() < resumeAt
                            ? $"Waiting until {resumeAt:u}"
                            : "Recovered after server restart",
                    UpdatedAtUtc = _timeProvider.GetUtcNow(),
                    CanCancel = true,
                    PointOfNoReturn = false,
                    Error = null
                },
                token), cancellationToken);
        }
        Signal();
    }

    private async Task<bool> ReconcileRosterAsync(AdminOperationRecord operation, CancellationToken token)
    {
        if (operation.Request.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("The persisted operation request must be a JSON object.");
        if (operation.Kind == AdminOperationKind.Remove)
            return await ReconcileRemovalAsync(operation, token);
        if (!operation.PointOfNoReturn || operation.GameKey is not { } key ||
            !TryGetGame(key, out var result) || result.RosterOperationId != operation.Id) return false;

        var (eventType, paths) = operation.Kind switch
        {
            AdminOperationKind.Create => ("game.created", new[] { "configuration" }),
            AdminOperationKind.Rebang => ("game.rebanged", new[] { "universe", "players", "configuration" }),
            AdminOperationKind.StartOver => ("game.started-over", new[] { "universe", "players" }),
            AdminOperationKind.Import => ("game.imported", new[] { "configuration", "universe" }),
            _ => throw new InvalidDataException("Unknown roster operation.")
        };
        await _administration.RecordRosterMutationAsync(key, eventType, paths, operation.Actor, operation.Id, token);
        return true;
    }

    private async Task<bool> ReconcileRemovalAsync(AdminOperationRecord operation, CancellationToken token)
    {
        if (!operation.PointOfNoReturn || operation.GameKey is not { } key ||
            operation.TargetUniverseId is not { } universeId ||
            operation.ProtectionArtifactPath is not { } path ||
            operation.ProtectionArtifactSha256 is not { } expectedHash ||
            TryGetGame(key, out _) || !File.Exists(path))
        {
            return false;
        }
        await using var artifact = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(artifact, token));
        if (!hash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase)) return false;
        artifact.Position = 0;
        var name = await ValidateProtectionArtifactAsync(artifact, key, universeId, token);
        await _administration.RecordGameRemovalAsync(key, name, operation.Actor, operation.Id, token);
        return true;
    }

    private bool GameExists(string key) => TryGetGame(key, out _);

    private bool TryGetGame(string key, out OpenTwGame game)
    {
        try
        {
            game = _administration.GetForExport(key);
            return true;
        }
        catch (KeyNotFoundException)
        {
            game = null!;
            return false;
        }
    }

    private void EnsureNotCanceled(string id)
    {
        if (_store.GetOperation(id).Status == AdminOperationStatus.Canceled)
        {
            throw new OperationCanceledException();
        }
    }

    private void Signal()
    {
        try { _signal.Release(); }
        catch (SemaphoreFullException) { /* An existing wake-up already covers this change. */ }
    }

    private static bool IsTerminal(AdminOperationStatus status) => status is
        AdminOperationStatus.Completed or AdminOperationStatus.Failed or
        AdminOperationStatus.Canceled;

    private void ValidateOptions(AdminOperationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Timing))
            throw new ArgumentOutOfRangeException(nameof(options), "Unknown administration operation timing.");
        if (options.NotBeforeUtc is not null && options.Timing != AdminOperationTiming.MaintenanceWindow)
            throw new ArgumentException("notBeforeUtc requires MaintenanceWindow operation timing.", nameof(options));
        if (options.Timing == AdminOperationTiming.MaintenanceWindow &&
            options.NotBeforeUtc is null)
        {
            throw new ArgumentException(
                "Maintenance-window operations require notBeforeUtc.");
        }
        if (options.Timing == AdminOperationTiming.MaintenanceWindow &&
            options.NotBeforeUtc <= _timeProvider.GetUtcNow())
        {
            throw new ArgumentException(
                "A scheduled operation must be set for a future date and time.");
        }
    }

    private void ValidateTargetUniverse(AdminOperationRecord operation)
    {
        var needsExistingUniverse = operation.Kind is AdminOperationKind.Remove or
            AdminOperationKind.Rebang or AdminOperationKind.StartOver ||
            (operation.Kind == AdminOperationKind.Import &&
                operation.Request.Deserialize<AdminImportOperationPayload>(JsonOptions)?.Replace == true);
        if (!needsExistingUniverse) return;

        if (operation.TargetUniverseId is not { } expected ||
            operation.GameKey is not { } key || !TryGetGame(key, out var game) ||
            game.UniverseId != expected)
        {
            throw new InvalidDataException("The target universe no longer matches the operation. Confirm and queue a new operation.");
        }
    }

    private Guid ConfirmGameIdentity(string key, string confirmation, string confirmName)
    {
        var game = _administration.GetForExport(key);
        if (!key.Equals(confirmation?.Trim(), StringComparison.OrdinalIgnoreCase) ||
            !game.Name.Equals(confirmName?.Trim(), StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Confirmation must exactly match game key '{game.Key}' and name '{game.Name}'.");
        }
        return game.UniverseId;
    }
}
