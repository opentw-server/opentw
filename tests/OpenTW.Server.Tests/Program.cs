using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

ReleaseAssetTests.Run();
if (args.Contains("--release-assets")) return;

CommerceAnsiTests.Run();
if (args.Contains("--commerce-ansi")) return;

AlienFighterDeploymentTests.Run();
if (args.Contains("--alien-fighters")) return;

await ConcurrentMapBuildIsSingleFlight();
await MapRevisionsAndLeases();
await MapFailureAndDisposal();
await ConcurrentTokensStayBounded();
await OrphanedMapsAreCollected();
await OrphanedMapRevisionNumbersCanRepeat();
await StateRecoveryRejectsMalformedManifests();
await RecoveredStateDoesNotReuseCorruptShards();
TraceContentIsRedacted();
TraceRetentionIsBounded();
AdminLoginWorkIsBounded();
AdminSessionsAreBounded();
SnapshotConfigurationIsIsolated();
ConfigurationInputsAreIsolated();
await ConfigurationExportsAreCoherent();
await OperationalFilesArePrivate();
PendingOperationsAreNotHiddenByHistory();
await OperationCancellationIsAtomic();
await RebangQueueAdmissionIsAtomic();
await AdminControlPersistenceTests.RunAsync();
await AdminEventStreamTests.RunAsync();
await AdminConfigurationReadTests.RunAsync();
await AdminConfigurationRecoveryTests.RunAsync();
await AdminActionRecoveryTests.RunAsync();
await AdminLiveEditOwnershipTests.RunAsync();
await AdminLiveEditRecoveryTests.RunAsync();
AdminSessionDisconnectRaceTests.Run();
await AdminOperationRecoveryTests.RunAsync();
await ExternCheckpointTests.RunAsync();
await AdminImportAdmissionTests.RunAsync();
await AdminOperationValidationTests.RunAsync();
await HealthEndpointBoundsTests.RunAsync();
await BusyGameDoesNotBlockOtherBackgroundTicks();
if (args.Contains("--populated-capacity")) MeasureSnapshotCost(populated: true);
else if (args.Contains("--capacity")) MeasureSnapshotCost();

static async Task ConcurrentMapBuildIsSingleFlight()
{
    using var fixture = new MapFixture();
    using var release = new ManualResetEventSlim();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var builds = 0;
    using var service = fixture.CreateService((game, directory, topology, token) =>
    {
        Interlocked.Increment(ref builds);
        entered.TrySetResult();
        if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
        return ClientMapArtifactBuilder.BuildAsync(game, directory, topology: topology, cancellationToken: token);
    });
    var callers = Enumerable.Range(0, 16).Select(_ => Task.Factory.StartNew(
        () => service.Prepare(fixture.Game), CancellationToken.None,
        TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
    await Task.Delay(50);
    release.Set();
    var tasks = await Task.WhenAll(callers);
    var artifacts = await Task.WhenAll(tasks);
    Check(builds == 1 && tasks.All(task => ReferenceEquals(task, tasks[0])), "map builds are single-flight under concurrent first requests");
    var artifact = artifacts[0];
    var digest = "sha-256=:" + Convert.ToBase64String(SHA256.HashData(await File.ReadAllBytesAsync(artifact.Path))) + ":";
    Check(artifact.ContentDigest == digest, "published map digest matches final file bytes");
}

static async Task MapRevisionsAndLeases()
{
    using var fixture = new MapFixture();
    var clock = new TestClock();
    using var service = fixture.CreateService(clock: clock);
    var oldArtifact = await service.Prepare(fixture.Game);
    var oldGrant = service.IssueDescriptor(fixture.Game)!;
    var held = service.Authorize("A", fixture.Game.UniverseId, "Bearer " + oldGrant.AccessToken);
    Check(held.Status == MapAuthorizationStatus.Success, "map download acquires a lease");
    var record = fixture.Game.ReadLiveRecord("sectors", "11");
    fixture.Game.EditLiveRecord("sectors", "11", record.Version, Enumerable.Range(1, 6)
        .ToDictionary(index => "Warp" + index, index => JsonSerializer.SerializeToElement(index)));
    var newArtifact = await service.Prepare(fixture.Game);
    Check(newArtifact.TopologyHash != oldArtifact.TopologyHash && newArtifact.Path != oldArtifact.Path,
        "topology revisions have distinct immutable artifacts");
    Check(service.Authorize("A", fixture.Game.UniverseId, "Bearer " + oldGrant.AccessToken).Status == MapAuthorizationStatus.UniverseChanged,
        "stale descriptor cannot download a different topology");
    clock.Advance(TimeSpan.FromSeconds(2));
    service.RunMaintenance();
    Check(File.Exists(oldArtifact.Path), "superseded map remains while its download lease is active");
    using var bytes = new MemoryStream();
    await service.StreamAsync(held, bytes, CancellationToken.None);
    Check(bytes.Length == oldArtifact.CompressedLength, "active download completes after topology replacement");
    held.Lease!.Dispose();
    held.Lease.Dispose();
    service.RunMaintenance();
    Check(!File.Exists(oldArtifact.Path) && File.Exists(newArtifact.Path) && service.CaptureMetrics().Artifacts == 1,
        "old revisions are collected after leases and tokens expire");
    var grant = service.IssueDescriptor(fixture.Game)!;
    var last = service.Authorize("A", fixture.Game.UniverseId, "Bearer " + grant.AccessToken);
    service.Dispose();
    last.Lease!.Dispose();
    Check(service.CaptureMetrics().ActiveDownloads == 0, "download lease disposal is safe after map service shutdown");
}

static async Task MapFailureAndDisposal()
{
    using var fixture = new MapFixture();
    var attempts = 0;
    using var service = fixture.CreateService((game, directory, topology, token) =>
        Interlocked.Increment(ref attempts) == 1
            ? Task.FromException<ClientMapArtifact>(new IOException("storage unavailable"))
            : ClientMapArtifactBuilder.BuildAsync(game, directory, topology: topology, cancellationToken: token));
    try { await service.Prepare(fixture.Game); throw new Exception("Expected failure."); }
    catch (IOException) { }
    var recovered = await service.Prepare(fixture.Game);
    Check(attempts == 2 && File.Exists(recovered.Path), "failed map builds can retry after storage recovery");
    service.Dispose();
    try { await service.Prepare(fixture.Game); throw new Exception("Expected disposal."); }
    catch (ObjectDisposedException) { Check(true, "disposed map service refuses new builds"); }
}

static async Task ConcurrentTokensStayBounded()
{
    using var fixture = new MapFixture();
    using var service = fixture.CreateService(maximumTokens: 3);
    await service.Prepare(fixture.Game);
    var grants = await Task.WhenAll(Enumerable.Range(0, 32).Select(index => Task.Run(
        () => service.IssueDescriptor(fixture.Game, "client-" + index))));
    Check(grants.Count(grant => grant is not null) == 3 && service.CaptureMetrics().ActiveTokens == 3,
        "concurrent descriptor issuance respects the hard token cap");
}

static async Task OrphanedMapsAreCollected()
{
    using var fixture = new MapFixture();
    string oldPath;
    using (var first = fixture.CreateService())
        oldPath = (await first.Prepare(fixture.Game)).Path;
    var replacement = OpenTwGame.CreateGenerated("A", "Replacement",
        new UniverseGenerationSettings(SectorCount: 64, Seed: 7602, AlienRaces: []));
    fixture.Games["A"] = replacement;
    using var restarted = fixture.CreateService();
    var current = await restarted.Prepare(replacement);
    restarted.RunMaintenance();
    Check(!File.Exists(oldPath) && File.Exists(current.Path), "orphaned artifacts from prior service instances are collected safely");
}

static async Task OrphanedMapRevisionNumbersCanRepeat()
{
    using var fixture = new MapFixture();
    static void Edit(OpenTwGame game, int[] warps)
    {
        var record = game.ReadLiveRecord("sectors", "11");
        game.EditLiveRecord("sectors", "11", record.Version, warps.Select((warp, index) => (warp, index))
            .ToDictionary(item => "Warp" + (item.index + 1), item => JsonSerializer.SerializeToElement(item.warp)));
    }
    Edit(fixture.Game, [1, 2, 3, 4, 5, 6]);
    string oldPath;
    using (var first = fixture.CreateService()) oldPath = (await first.Prepare(fixture.Game)).Path;
    var restored = OpenTwGame.RestoreSnapshot(fixture.Game.CaptureSnapshot());
    Edit(restored, [1, 2, 3, 4, 5, 7]);
    fixture.Games["A"] = restored;
    using var restarted = fixture.CreateService();
    var current = await restarted.Prepare(restored);
    restarted.RunMaintenance();
    Check(!File.Exists(oldPath) && File.Exists(current.Path),
        "disk collection distinguishes topology hashes when revision numbers repeat after restart");
}

static void Check(bool success, string message)
{
    if (!success) throw new InvalidOperationException(message);
    Console.WriteLine("PASS " + message);
}

static async Task StateRecoveryRejectsMalformedManifests()
{
    var directory = Path.Combine(Path.GetTempPath(), "opentw-state-recovery-" + Guid.NewGuid().ToString("N"));
    try
    {
        var path = Path.Combine(directory, "state.json");
        var store = new JsonGameStateStore(path);
        var game = OpenTwGame.CreateDemo();
        await store.SaveAsync([game]);
        await store.SaveAsync([game]);
        var files = Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories).Append(store.BackupPath);
        if (!OperatingSystem.IsWindows())
            foreach (var file in files)
                Check(File.GetUnixFileMode(file) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                    "new state, shard, and backup files are owner-only");
        var valid = await File.ReadAllTextAsync(path);
        var badManifests = new[]
        {
            "{\"Format\":\"opentw-sharded-state\",\"SchemaVersion\":1}",
            "{\"Format\":\"opentw-sharded-state\",\"SchemaVersion\":1,\"GameShards\":[{\"Key\":\"\",\"RelativePath\":\"missing.json\"}]}",
            "{\"Format\":\"opentw-sharded-state\",\"SchemaVersion\":1,\"GameShards\":[null]}",
            "{\"Format\":\"opentw-sharded-state\",\"SchemaVersion\":1,\"GameShards\":[{\"Key\":\"A\",\"RelativePath\":\"../outside.json\"}]}",
            "{\"SchemaVersion\":1,\"Games\":null}"
        };
        foreach (var malformed in badManifests)
        {
            await File.WriteAllTextAsync(path, malformed);
            var recovered = await store.LoadOrCreateDemoAsync();
            Check(recovered.UsedBackup && recovered.Games.Count == 1,
                "malformed primary metadata falls back to a valid backup");
        }
        await File.WriteAllTextAsync(path, valid);
        var named = OpenTwGame.CreateGenerated("A", "opentw-sharded-state",
            new UniverseGenerationSettings(SectorCount: 64, Seed: 7603, AlienRaces: []));
        await store.WritePortableSnapshotAsync(path, [named]);
        Check(!(await store.UsesShardedStateAsync()) && !(await store.LoadOrCreateDemoAsync()).UsedBackup,
            "portable snapshots are not misidentified by a game name matching the manifest format");
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}

static async Task RecoveredStateDoesNotReuseCorruptShards()
{
    var directory = Path.Combine(Path.GetTempPath(), "opentw-shard-recovery-" + Guid.NewGuid().ToString("N"));
    try
    {
        var path = Path.Combine(directory, "state.json");
        var store = new JsonGameStateStore(path);
        var games = new[] { "A", "B" }.ToDictionary(key => key, key => OpenTwGame.CreateGenerated(key, "Recovery " + key,
            new UniverseGenerationSettings(SectorCount: 64, Seed: key[0], AlienRaces: [])));
        await store.SaveAsync(games.Values);
        await store.SaveAsync(games.Values);
        using (var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(path)))
        {
            var shard = manifest.RootElement.GetProperty("GameShards").EnumerateArray()
                .Single(item => item.GetProperty("Key").GetString() == "A").GetProperty("RelativePath").GetString()!;
            await File.WriteAllTextAsync(Path.Combine(directory, shard), "{corrupt shard");
        }
        var recovered = await store.LoadOrCreateDemoAsync();
        Check(recovered.UsedBackup && recovered.Games.Count == 2, "corrupt game shard falls back to the previous complete manifest");
        recovered.Games["B"].ConfigureUndergroundPassword("RECOVERED PASSWORD");
        await store.SaveChangedAsync(recovered.Games, ["B"]);
        var reloaded = await new JsonGameStateStore(path).LoadOrCreateDemoAsync();
        Check(!reloaded.UsedBackup && reloaded.Games["B"].UndergroundPassword == "RECOVERED PASSWORD",
            "first save after backup recovery replaces every corrupt primary shard reference");
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}

static void TraceContentIsRedacted()
{
    var directory = Path.Combine(Path.GetTempPath(), "opentw-trace-privacy-" + Guid.NewGuid().ToString("N"));
    try
    {
        using (var trace = new CrawlerSessionTrace(directory, new IPEndPoint(IPAddress.Loopback, 1234)))
        {
            trace.Record("input.parsed", new { Text = "password-secret", Echo = "password-secret", Submit = true });
            trace.Record("arbitrary", "another-secret");
            trace.CaptureContent = () => true;
            trace.Wire("wire.received", Encoding.ASCII.GetBytes("burst-secret"));
            trace.Record("command.begin", new { Text = "safe-menu-command" });
            trace.Wire("wire.sent", Encoding.ASCII.GetBytes("safe-menu-output"));
            trace.CaptureContent = () => throw new InvalidOperationException("policy unavailable");
            trace.Wire("wire.sent", Encoding.ASCII.GetBytes("game-secret"));
            trace.Record("command.begin", new { Text = "game-secret", count = 11 });
        }
        var lines = Directory.GetFiles(directory).SelectMany(File.ReadAllLines).Select(line => JsonDocument.Parse(line)).ToArray();
        try
        {
            var text = string.Join("\n", lines.Select(line => line.RootElement.GetRawText()));
            Check(!text.Contains("secret", StringComparison.Ordinal) && text.Contains("safe-menu-command", StringComparison.Ordinal),
                "trace keeps safe discovery commands but redacts credentials and game content by default");
            var received = lines.Single(line => line.RootElement.GetProperty("kind").GetString() == "wire.received")
                .RootElement.GetProperty("data");
            Check(received.GetProperty("redacted").GetBoolean() && !received.TryGetProperty("base64", out _),
                "trace never retains inbound TCP packets, including prefetched password bursts");
            var sent = lines.First(line => line.RootElement.GetProperty("kind").GetString() == "wire.sent")
                .RootElement.GetProperty("data");
            Check(Encoding.ASCII.GetString(Convert.FromBase64String(sent.GetProperty("base64").GetString()!)) == "safe-menu-output",
                "trace retains outbound discovery bytes when capture policy explicitly allows them");
            if (!OperatingSystem.IsWindows())
                foreach (var file in Directory.GetFiles(directory))
                    Check(File.GetUnixFileMode(file) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                        "trace files are owner-readable and owner-writable only");
        }
        finally { foreach (var line in lines) line.Dispose(); }
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}

static void TraceRetentionIsBounded()
{
    var directory = Path.Combine(Path.GetTempPath(), "opentw-trace-retention-" + Guid.NewGuid().ToString("N"));
    var options = new CrawlerTraceOptions(2048, 2, 8192, 4);
    try
    {
        for (var session = 0; session < 4; session++)
        {
            using var trace = new CrawlerSessionTrace(directory, new IPEndPoint(IPAddress.Loopback, 1234), options);
            trace.CaptureContent = () => true;
            for (var record = 0; record < 100; record++)
                trace.Record("retention", new { text = new string('x', 150) });
            trace.Dispose();
            trace.Dispose();
            var parts = new DirectoryInfo(directory).GetFiles("*.jsonl");
            Check(parts.Length <= options.DirectoryFiles && parts.Sum(file => file.Length) <= options.DirectoryBytes &&
                parts.All(file => file.Length <= options.PartBytes), "trace rotation bounds parts and directory storage, session " + session);
        }
        var traces = Enumerable.Range(0, 4).Select(_ => new CrawlerSessionTrace(directory,
            new IPEndPoint(IPAddress.Loopback, 1234), options)).ToArray();
        try
        {
            try { using var excess = new CrawlerSessionTrace(directory, new IPEndPoint(IPAddress.Loopback, 1234), options); throw new Exception("Expected trace limit."); }
            catch (IOException) { Check(true, "trace session cap refuses excess captures without affecting existing sessions"); }
        }
        finally { foreach (var trace in traces) trace.Dispose(); }
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}

static void AdminLoginWorkIsBounded()
{
    using var limiter = new AdminLoginLimiter(2, 3);
    var firstAccepted = limiter.TryEnter(out var first, out _);
    var secondAccepted = limiter.TryEnter(out var second, out _);
    Check(firstAccepted && secondAccepted,
        "admin login admits work up to its concurrency limit");
    Check(!limiter.TryEnter(out _, out var busyRetry) && busyRetry >= 1,
        "admin login rejects excess concurrent password work without queuing");
    first!.Dispose();
    second!.Dispose();
    Check(limiter.TryEnter(out var last, out _), "admin login slots return when work completes");
    last!.Dispose();
    Check(!limiter.TryEnter(out _, out var rateRetry) && rateRetry > 1,
        "admin login bounds attempts even after concurrency slots return");
}

static void AdminSessionsAreBounded()
{
    var directory = Path.Combine(Path.GetTempPath(), "opentw-admin-session-" + Guid.NewGuid().ToString("N"));
    try
    {
        var identities = AdminIdentityStore.Load(Path.Combine(directory, "state.json"), "admin", "test-password");
        var identity = identities.Accounts.Single();
        var gameAdmin = identities.SaveAccount(null, new("game-admin", "Game admin", AdminRole.GameAdmin, ["A"], true, "test-password"), ["A", "B"]);
        gameAdmin.GameKeys[0] = "B";
        Check(identities.Find(gameAdmin.Id)!.GameKeys.SequenceEqual(["A"]), "admin account permission arrays cannot mutate stored identities");
        var clock = new TestClock();
        var store = new AdminWebSessionStore(identities, clock, 2, 1);
        var first = store.CreateSession(identity);
        clock.Advance(TimeSpan.FromSeconds(1));
        var second = store.CreateSession(identity);
        static HttpRequest Request(string token)
        {
            var context = new DefaultHttpContext();
            context.Request.Headers.Cookie = AdminWebSessionStore.CookieName + "=" + token;
            return context.Request;
        }
        Check(store.Resolve(Request(first)) is null && store.Resolve(Request(second)) is not null,
            "per-account browser session cap evicts the oldest session");
        store.CreateSession(gameAdmin);
        var third = identities.SaveAccount(null, new("other-admin", "Other admin", AdminRole.GameAdmin, ["B"], true, "test-password"), ["A", "B"]);
        store.CreateSession(third);
        Check(store.Resolve(Request(second)) is null, "global browser session cap evicts the oldest session");
        var expiring = store.CreateSession(identity);
        clock.Advance(TimeSpan.FromHours(13));
        Check(store.Resolve(Request(expiring)) is null, "browser session expiry uses the configured clock");
    }
    finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
}

static void SnapshotConfigurationIsIsolated()
{
    var planet = OpenTwGame.DefaultPlanetClasses[0] with { CitadelUpgradeDays = new[] { 4, 4, 5, 10, 5, 15 } };
    var game = OpenTwGame.CreateGenerated("A", "Snapshot isolation",
        new UniverseGenerationSettings(SectorCount: 64, Seed: 7604, AlienRaces: [], PlanetClasses: [planet]));
    var snapshot = game.CaptureSnapshot();
    ((IList<int>)snapshot.ActivePlanetClasses![0].CitadelUpgradeDays)[0] = 999;
    ((IList<int>)snapshot.GenerationSettings!.PlanetClasses![0].CitadelUpgradeDays)[1] = 999;
    ((IList<PlanetClassDefinition>)snapshot.ActivePlanetClasses)[0] = planet with { Name = "changed" };
    var fresh = game.CaptureSnapshot();
    Check(fresh.ActivePlanetClasses![0].Name == planet.Name && fresh.ActivePlanetClasses[0].CitadelUpgradeDays[0] == 4 &&
        fresh.GenerationSettings!.PlanetClasses![0].CitadelUpgradeDays[1] == 4,
        "snapshot catalogs and nested configuration arrays cannot mutate live game configuration");
}

static void ConfigurationInputsAreIsolated()
{
    var unchanged = OpenTwGame.CreateDemo();
    var noOp = unchanged.ApplyConfigurationLive(unchanged.Name, unchanged.GenerationSettings,
        unchanged.GameplayRules, unchanged.RefitPrices, unchanged.UndergroundPassword);
    Check(!noOp.Effects.Contains("gameplay-rules"),
        "detached but unchanged access schedules do not produce a false rules update");
    var days = new[] { 4, 4, 5, 10, 5, 15 };
    var planets = new[] { OpenTwGame.DefaultPlanetClasses[0] with { CitadelUpgradeDays = days } };
    var schedule = new[] { new DailyAccessScheduleEntry(0, GameAccessMode.Multiplayer) };
    var settings = new UniverseGenerationSettings(SectorCount: 64, Seed: 7606, AlienRaces: [], PlanetClasses: planets);
    var rules = GameplayRuleSettings.Default with { AccessSchedule = schedule };
    var game = OpenTwGame.CreateGenerated("A", "Configuration ownership", settings, gameplayRules: rules);
    days[0] = 999;
    planets[0] = planets[0] with { Name = "external replacement" };
    schedule[0] = new(0, GameAccessMode.Closed);
    Check(game.ActivePlanetClasses[0].CitadelUpgradeDays[0] == 4 &&
        game.GenerationSettings!.PlanetClasses![0].Name != "external replacement" &&
        game.GameplayRules.AccessSchedule![0].Mode == GameAccessMode.Multiplayer,
        "constructor configuration collections are detached from their callers");
    static bool RejectsMutation(Action mutate)
    {
        try { mutate(); return false; }
        catch (NotSupportedException) { return true; }
    }
    Check(RejectsMutation(() => ((IList<int>)game.ActivePlanetClasses[0].CitadelUpgradeDays)[0] = 998) &&
        RejectsMutation(() => ((IList<PlanetClassDefinition>)game.GenerationSettings!.PlanetClasses!)[0] = planets[0]) &&
        RejectsMutation(() => ((IList<ShipClassDefinition>)game.ActiveShipClasses)[0] = game.ActiveShipClasses[0]),
        "published catalog collections reject in-place mutation");
    var exportedRules = game.GameplayRules;
    exportedRules.AccessSchedule![0] = new(0, GameAccessMode.Closed);
    Check(game.GameplayRules.AccessSchedule![0].Mode == GameAccessMode.Multiplayer,
        "published access schedules cannot change live admission policy");
    days[0] = 6;
    planets[0] = OpenTwGame.DefaultPlanetClasses[0] with { CitadelUpgradeDays = days };
    schedule[0] = new(0, GameAccessMode.Multiplayer);
    game.ApplyConfigurationLive(game.Name, settings, rules, game.RefitPrices, game.UndergroundPassword);
    days[0] = 997;
    schedule[0] = new(0, GameAccessMode.Closed);
    Check(game.ActivePlanetClasses[0].CitadelUpgradeDays[0] == 6 &&
        game.GameplayRules.AccessSchedule![0].Mode == GameAccessMode.Multiplayer,
        "live configuration updates take ownership before publishing settings");
}

static async Task ConfigurationExportsAreCoherent()
{
    var first = OpenTwGame.DefaultPlanetClasses[0] with { Name = "First planet" };
    var second = first with { Name = "Second planet" };
    var settings = new UniverseGenerationSettings(SectorCount: 64, Seed: 7607, AlienRaces: [], PlanetClasses: [first]);
    var game = OpenTwGame.CreateGenerated("A", "First", settings);
    var captured = game.CaptureConfiguration();
    Check(captured.UndergroundPassword is null, "configuration snapshots omit secrets unless explicitly requested");
    using var stop = new CancellationTokenSource();
    var writer = Task.Run(() =>
    {
        while (!stop.IsCancellationRequested)
        {
            game.ApplyConfigurationLive("Second", settings with { PlanetClasses = new[] { second } }, game.GameplayRules,
                game.RefitPrices, game.UndergroundPassword);
            game.ApplyConfigurationLive("First", settings, game.GameplayRules, game.RefitPrices, game.UndergroundPassword);
        }
    });
    try
    {
        for (var index = 0; index < 24; index++)
        {
            using var stream = new MemoryStream();
            await OpenTwGamePackageCodec.WriteAsync(stream, game, includeSecrets: false);
            stream.Position = 0;
            var contents = await OpenTwGamePackageCodec.ReadConfigurationAsync(stream);
            if (contents.GenerationSettings.PlanetClasses![0].Name != contents.Name + " planet")
                throw new InvalidOperationException("Export mixed configuration versions.");
        }
    }
    finally { stop.Cancel(); await writer; }
    Check(captured.Name == "First" && captured.PlanetClasses[0].Name == "First planet",
        "captured configuration stays stable across later live changes");
    Check(true, "concurrent configuration exports contain one coherent settings and catalog version");
}

static async Task OperationalFilesArePrivate()
{
    if (OperatingSystem.IsWindows()) return;
    var root = Path.Combine(Path.GetTempPath(), "opentw-file-modes-" + Guid.NewGuid().ToString("N"));
    try
    {
        var path = Path.Combine(root, "state.json");
        var store = new JsonGameStateStore(path);
        var game = OpenTwGame.CreateGenerated("A", "Private files",
            new UniverseGenerationSettings(SectorCount: 64, AlienRaces: []));
        await store.SaveAsync([game]);
        var control = AdminControlStore.Load(path);
        await control.RecordEventAsync("review", "A", 1, new { text = "private audit data" });
        var lifecycle = new GameStateLifecycleManager(store);
        var backup = Path.Combine(root, "protected.json");
        var export = Path.Combine(root, "edit.otw");
        await lifecycle.BackupAsync(backup);
        await lifecycle.ExportGameAsync("A", export);
        foreach (var file in new[] { control.Path, backup, export })
            Check(File.GetUnixFileMode(file) == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                "operational audit, backup, and edit exports are created owner-only: " + Path.GetFileName(file));
    }
    finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
}

static void PendingOperationsAreNotHiddenByHistory()
{
    var root = Path.Combine(Path.GetTempPath(), "opentw-operation-history-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var path = Path.Combine(root, "state.json");
        var start = DateTimeOffset.UtcNow;
        var pending = new AdminOperationRecord("old-pending", AdminOperationKind.Create, "A", "review",
            AdminOperationStatus.WaitingForSchedule, 5, "scheduled", start, start,
            AdminOperationTiming.MaintenanceWindow, start.AddHours(1), false, true, false,
            JsonSerializer.SerializeToElement(new { }));
        var history = Enumerable.Range(1, 1_001).Select(index => pending with
        {
            Id = "done-" + index,
            CreatedAtUtc = start.AddSeconds(index),
            Status = AdminOperationStatus.Completed
        }).Append(pending).ToArray();
        File.WriteAllText(path + ".admin.json", JsonSerializer.Serialize(new AdminControlSnapshot(1, 0,
            new Dictionary<string, long>(), [], [], history)));
        var control = AdminControlStore.Load(path);
        Check(control.GetOperations(1_000).All(item => item.Id != pending.Id) &&
            control.GetPendingOperations().Single().Id == pending.Id,
            "scheduled and recovering operations remain visible beyond the paged history limit");
    }
    finally { Directory.Delete(root, true); }
}

static async Task OperationCancellationIsAtomic()
{
    var root = Path.Combine(Path.GetTempPath(), "opentw-operation-cancel-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var store = AdminControlStore.Load(Path.Combine(root, "state.json"));
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < 16; index++)
        {
            var id = "cancel-race-" + index;
            var pending = new AdminOperationRecord(id, AdminOperationKind.Rebang, "A" + index, "review",
                AdminOperationStatus.Validating, 40, "validating", now, now, AdminOperationTiming.Now,
                null, false, true, false, JsonSerializer.SerializeToElement(new { }));
            await store.AddOperationAsync(pending, CancellationToken.None);
            async Task<bool> Cancel()
            {
                try { await store.CancelOperationAsync(id, "review", now); return true; }
                catch (InvalidOperationException) { return false; }
            }
            async Task<bool> Start()
            {
                try
                {
                    await store.UpdateOperationAsync(id, current => current with
                    {
                        Status = AdminOperationStatus.Generating,
                        CanCancel = false,
                        PointOfNoReturn = true
                    });
                    return true;
                }
                catch (OperationCanceledException) { return false; }
            }
            var results = index % 2 == 0
                ? await Task.WhenAll(Cancel(), Start())
                : await Task.WhenAll(Start(), Cancel());
            var final = store.GetOperation(id);
            if (results.Count(success => success) != 1 ||
                (final.Status == AdminOperationStatus.Canceled) == final.PointOfNoReturn)
                throw new InvalidOperationException("Cancellation and destructive start both committed.");
            if (final.Status == AdminOperationStatus.Canceled)
            {
                try
                {
                    await store.UpdateOperationAsync(id, current => current with { Status = AdminOperationStatus.WaitingForSessions });
                    throw new Exception("Canceled operation was revived.");
                }
                catch (OperationCanceledException) { }
            }
        }
        var restored = AdminControlStore.Load(Path.Combine(root, "state.json"));
        Check(restored.GetOperations().Count(item => item.Status == AdminOperationStatus.Canceled) == 8,
            "cancellation and destructive start are mutually exclusive and survive reload");
        Check(restored.GetPendingOperations().Count == 8,
            "canceled operations cannot be revived by queued progress updates");
    }
    finally { Directory.Delete(root, true); }
}

static async Task RebangQueueAdmissionIsAtomic()
{
    var root = Path.Combine(Path.GetTempPath(), "opentw-rebang-admission-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        var path = Path.Combine(root, "state.json");
        var store = AdminControlStore.Load(path);
        var now = DateTimeOffset.UtcNow;
        var template = new AdminOperationRecord("pending", AdminOperationKind.Rebang, "A", "review",
            AdminOperationStatus.WaitingForSchedule, 5, "scheduled", now, now,
            AdminOperationTiming.MaintenanceWindow, now.AddHours(1), false, true, false,
            JsonSerializer.SerializeToElement(new { }));
        var attempts = Enumerable.Range(0, 16).Select(index => Task.Run(async () =>
        {
            try
            {
                await store.AddOperationAsync(template with
                {
                    Id = "race-" + index,
                    GameKey = index % 2 == 0 ? "A" : "a"
                }, CancellationToken.None);
                return true;
            }
            catch (InvalidOperationException) { return false; }
        }));
        var results = await Task.WhenAll(attempts);
        Check(results.Count(success => success) == 1 && store.GetPendingOperations().Count == 1,
            "concurrent rebang requests for one game admit exactly one operation");
        var winner = store.GetPendingOperations().Single();
        await store.CancelOperationAsync(winner.Id, "review", now);
        await store.AddOperationAsync(template, CancellationToken.None);
        await store.AddOperationAsync(template with { Id = "other-game", GameKey = "B" }, CancellationToken.None);
        Check(store.GetPendingOperations().Count == 2,
            "canceled rebangs release admission without blocking another game");

        var history = Enumerable.Range(1, 1_001).Select(index => template with
        {
            Id = "done-" + index,
            CreatedAtUtc = now.AddSeconds(index),
            Status = AdminOperationStatus.Completed
        }).Append(template).ToArray();
        File.WriteAllText(path + ".admin.json", JsonSerializer.Serialize(new AdminControlSnapshot(1, 0,
            new Dictionary<string, long>(), [], [], history)));
        store = AdminControlStore.Load(path);
        try
        {
            await store.AddOperationAsync(template with { Id = "duplicate" }, CancellationToken.None);
            throw new Exception("A duplicate rebang bypassed the history window.");
        }
        catch (InvalidOperationException)
        {
            Check(store.GetPendingOperations().Count == 1,
                "rebang admission examines pending operations beyond the paged history limit");
        }
    }
    finally { Directory.Delete(root, true); }
}

static void MeasureSnapshotCost(bool populated = false)
{
    foreach (var sectors in new[] { 10_000, 100_000 })
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var game = OpenTwGame.CreateGenerated("A", "Snapshot capacity",
            new UniverseGenerationSettings(SectorCount: sectors, Seed: 7605, AlienRaces: [],
                MaximumUsers: populated ? 1_000 : 200, MaximumShips: populated ? 2_000 : 800),
            gameplayRules: GameplayRuleSettings.Default with { NewPlayerPlanetsEnabled = false });
        var generationMs = watch.Elapsed.TotalMilliseconds;
        if (populated)
        {
            for (var index = 0; index < 1_000; index++)
                game.Leave(game.Join("Capacity " + index));
        }
        for (var sample = 1; sample <= (populated ? 3 : 1); sample++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            watch.Restart();
            var snapshot = game.CaptureSnapshot();
            Console.WriteLine($"MEASURE snapshot sectors={sectors} players={snapshot.Players.Count} ships={snapshot.Players.Sum(player => player.Ships.Count)} sample={sample} generationMs={generationMs:F1} captureMs={watch.Elapsed.TotalMilliseconds:F1} allocatedBytes={GC.GetAllocatedBytesForCurrentThread() - allocated} rows={snapshot.Sectors.Count}");
        }
    }
}

static async Task BusyGameDoesNotBlockOtherBackgroundTicks()
{
    var busy = OpenTwGame.CreateDemo();
    var other = OpenTwGame.CreateDemo();
    using var release = new ManualResetEventSlim();
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var owner = Task.Factory.StartNew(() => busy.TryAdvanceBackgroundActors(_ =>
    {
        entered.TrySetResult();
        if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
        return 1;
    }, out _), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    try
    {
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(!busy.TryAdvanceBackgroundActors(_ => throw new Exception("Busy game callback ran."), out var deferred) && deferred == 0,
            "background pump defers a busy game without running its actor callback");
        Check(other.TryAdvanceBackgroundActors(_ => 3, out var changes) && changes == 3,
            "another game's actor tick proceeds while the first game's gate is held");
        Check(busy.CaptureExecutionGateMetrics().BackgroundTicksDeferred == 1,
            "deferred background ticks are visible in execution-gate metrics");
    }
    finally { release.Set(); await owner; }
    Check(busy.TryAdvanceBackgroundActors(_ => 2, out var retried) && retried == 2,
        "busy game's actor work retries after its gate is released");
    try { busy.TryAdvanceBackgroundActors(_ => throw new IOException("actor failed"), out _); }
    catch (IOException) { }
    Check(busy.TryAdvanceBackgroundActors(_ => 1, out _), "actor failure does not retain the game's execution gate");
}

sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => now;
    public void Advance(TimeSpan amount) => now += amount;
}

sealed class MapFixture : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opentw-map-review-" + Guid.NewGuid().ToString("N"));
    public OpenTwGame Game { get; } = OpenTwGame.CreateGenerated("A", "Map review",
        new UniverseGenerationSettings(SectorCount: 64, Seed: 7601, AlienRaces: []));
    public ConcurrentDictionary<string, OpenTwGame> Games { get; } = new(StringComparer.OrdinalIgnoreCase);
    public MapFixture() => Games["A"] = Game;
    public ClientMapService CreateService(
        Func<OpenTwGame, string, OpenTwTopologySnapshot, CancellationToken, Task<ClientMapArtifact>>? builder = null,
        TimeProvider? clock = null, int maximumTokens = 128) => new(Games, directory, new Uri("http://127.0.0.1:2005"),
            clock, null, ClientMapServiceOptions.Default with
            {
                TokenLifetime = TimeSpan.FromSeconds(1),
                MaximumTokens = maximumTokens,
                DownloadLimitPerMinute = 100,
                DownloadBytesPerSecond = 0,
                MaintenanceInterval = TimeSpan.FromHours(1),
                SupersededArtifactRetention = TimeSpan.Zero
            }, builder ?? ((game, path, topology, token) => ClientMapArtifactBuilder.BuildAsync(
                game, path, topology: topology, cancellationToken: token)));
    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }
}
