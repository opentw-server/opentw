using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminOperationRecoveryTests
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-operation-storage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var game = OpenTwGame.CreateDemo();
        var games = new ConcurrentDictionary<string, OpenTwGame>();
        games[game.Key] = game;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task? gateOwner = null;
        AdminOperationService? operations = null;
        GameStateSaveCoordinator? saves = null;
        try
        {
            var path = Path.Combine(root, "state.json");
            saves = new GameStateSaveCoordinator(new JsonGameStateStore(path), games);
            var store = AdminControlStore.Load(path);
            var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
            var administration = new RuntimeGameAdministration(games, saves, sessions, store);
            operations = new AdminOperationService(store, administration, sessions, saves);
            gateOwner = Task.Factory.StartNew(() => game.TryAdvanceBackgroundActors(_ =>
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException();
                return 0;
            }, out _), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            if (!entered.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            var operation = await operations.EnqueueRemoveAsync(game.Key, new(game.Key, game.Name), "review", CancellationToken.None);
            await WaitUntil(() => store.GetOperation(operation.Id).Status == AdminOperationStatus.Snapshotting);
            File.Delete(store.Path);
            Directory.CreateDirectory(store.Path);
            release.Set();
            await gateOwner;
            await Task.Delay(500);
            var worker = (Task)typeof(AdminOperationService).GetField("_worker", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(operations)!;
            Check(!worker.IsFaulted, "failed operation-status persistence does not kill the administration worker");
            Directory.Delete(store.Path);
            await WaitUntil(() => store.GetOperation(operation.Id).Status == AdminOperationStatus.Failed);
            Check(games.ContainsKey(game.Key) && !store.GetOperation(operation.Id).PointOfNoReturn,
                "storage recovery records failure without rerunning the interrupted destructive operation");
            var next = await operations.EnqueueCreateAsync(new(new("B", "After recovery",
                new UniverseGenerationSettings(SectorCount: 32, AlienRaces: []), GameplayRuleSettings.Default)),
                "review", CancellationToken.None);
            await WaitUntil(() => store.GetOperation(next.Id).Status == AdminOperationStatus.Completed);
            Check(games.ContainsKey("B"), "administration worker executes later jobs after storage recovery");
            await operations.DisposeAsync();
            operations = null;
            await RestartRecoveryWaitsForStorage(root, games, saves, sessions);
            await DurableReceiptWinsOverCompletionWriteFailure(root, games, saves, sessions);
            await InterruptedRemovalRecoversAudit(root);
            await RosterReplacementRecovery(root);
            await ReplayUncommittedRosterWork(root);
            await RestoredUniverseRejectsStaleRemoval(root);
        }
        finally
        {
            release.Set();
            if (gateOwner is not null) await gateOwner;
            var controlPath = Path.Combine(root, "state.json.admin.json");
            if (Directory.Exists(controlPath)) Directory.Delete(controlPath);
            if (operations is not null)
            {
                try { await operations.DisposeAsync(); }
                catch (IOException) { }
            }
            if (saves is not null) await saves.DisposeAsync();
            Directory.Delete(root, true);
        }
    }

    private static async Task ReplayUncommittedRosterWork(string root)
    {
        var settings = new UniverseGenerationSettings(SectorCount: 32, Seed: 483, AlienRaces: []);
        foreach (var kind in new[] { AdminOperationKind.Create, AdminOperationKind.Rebang,
                     AdminOperationKind.StartOver, AdminOperationKind.Import })
        {
            var path = Path.Combine(root, $"uncommitted-{kind}.json");
            var store = AdminControlStore.Load(path);
            const string key = "B";
            var original = OpenTwGame.CreateGenerated(key, "Original", settings);
            var games = new ConcurrentDictionary<string, OpenTwGame> { ["A"] = OpenTwGame.CreateDemo() };
            var replace = kind is AdminOperationKind.Rebang or AdminOperationKind.StartOver;
            if (replace) games[key] = original;
            var stagedPath = path + ".upload";
            if (kind == AdminOperationKind.Import)
            {
                await using var output = File.Create(stagedPath);
                await OpenTwGamePackageCodec.WriteAsync(output, original);
            }
            var configuration = new AdminGameConfiguration(key, "Recovered", settings, GameplayRuleSettings.Default);
            object request = kind switch
            {
                AdminOperationKind.Create => new AdminCreateOperationRequest(configuration),
                AdminOperationKind.Rebang => new AdminRebangOperationRequest(configuration, key, original.Name),
                AdminOperationKind.StartOver => new AdminStartOverOperationRequest(key, original.Name),
                _ => new AdminImportOperationPayload(stagedPath, key, null, false, null, null, new())
            };
            var now = DateTimeOffset.UtcNow;
            const string id = "uncommitted";
            await store.AddOperationAsync(new(id, kind, key, "review", AdminOperationStatus.Generating,
                65, "interrupted before checkpoint", now, now, AdminOperationTiming.Now, null, false, false, true,
                JsonSerializer.SerializeToElement(request), TargetUniverseId: replace ? original.UniverseId : null),
                CancellationToken.None);

            var state = new JsonGameStateStore(path);
            await state.SaveAsync(games.Values);
            var restarted = new ConcurrentDictionary<string, OpenTwGame>((await state.LoadOrCreateDemoAsync()).Games);
            var reopened = AdminControlStore.Load(path);
            await using var saves = new GameStateSaveCoordinator(state, restarted);
            var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
            var admin = new RuntimeGameAdministration(restarted, saves, sessions, reopened);
            await using var worker = new AdminOperationService(reopened, admin, sessions, saves);
            await WaitUntil(() => reopened.GetOperation(id).Status is AdminOperationStatus.Completed or AdminOperationStatus.Failed);
            var durable = (await state.LoadOrCreateDemoAsync()).Games;
            Check(reopened.GetOperation(id).Status == AdminOperationStatus.Completed &&
                durable[key].RosterOperationId == id && (!replace || durable[key].UniverseId != original.UniverseId) &&
                reopened.GetActivity().Count(entry => entry.OperationId == id && entry.Outcome == "succeeded") == 1,
                $"{kind} resumes from a pre-checkpoint restart and commits one result");
        }
    }

    private static async Task RosterReplacementRecovery(string root)
    {
        var cases = new[]
        {
            (AdminOperationKind.Create, false, "game.created"),
            (AdminOperationKind.Rebang, true, "game.rebanged"),
            (AdminOperationKind.StartOver, true, "game.started-over"),
            (AdminOperationKind.Import, false, "game.imported"),
            (AdminOperationKind.Import, true, "game.imported")
        };
        foreach (var (kind, replace, audit) in cases)
        {
            const string key = "B";
            const string id = "replacement";
            var statePath = Path.Combine(root, $"roster-{kind}-{replace}.json");
            var state = new JsonGameStateStore(statePath);
            var store = AdminControlStore.Load(statePath);
            var settings = new UniverseGenerationSettings(SectorCount: 32, Seed: 483, AlienRaces: []);
            var config = new AdminGameConfiguration(key, "Replacement", settings, GameplayRuleSettings.Default);
            var original = OpenTwGame.CreateGenerated(key, "Original", settings);
            var games = new ConcurrentDictionary<string, OpenTwGame> { ["A"] = OpenTwGame.CreateDemo() };
            if (replace) games[key] = original;
            var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
            var now = DateTimeOffset.UtcNow;
            var imported = OpenTwGame.CreateGenerated(key, "Import", settings);
            Guid committedIdentity;
            await using (var saves = new GameStateSaveCoordinator(state, games))
            {
                await saves.FlushAsync(CancellationToken.None);
                var admin = new RuntimeGameAdministration(games, saves, sessions, store);
                object request = kind switch
                {
                    AdminOperationKind.Create => new AdminCreateOperationRequest(config),
                    AdminOperationKind.Rebang => new AdminRebangOperationRequest(config, key, original.Name),
                    AdminOperationKind.StartOver => new AdminStartOverOperationRequest(key, original.Name),
                    _ => new { }
                };
                await store.AddOperationAsync(new(id, kind, key, "review", AdminOperationStatus.Generating,
                    65, "interrupted", now, now, AdminOperationTiming.Now, null, false, false, true,
                    JsonSerializer.SerializeToElement(request), TargetUniverseId: replace ? original.UniverseId : null),
                    CancellationToken.None);

                Task Apply() => kind switch
                {
                    AdminOperationKind.Create => admin.CreateAsync(config, CancellationToken.None, "review", id),
                    AdminOperationKind.Rebang => admin.RebangAsync(key, config, key, CancellationToken.None, "review", id),
                    AdminOperationKind.StartOver => admin.ResetAsync(key, key, CancellationToken.None, "review", id),
                    _ => admin.ImportAsync(imported, replace, key, CancellationToken.None, "review", id)
                };

                Directory.Move(state.ShardDirectoryPath, state.ShardDirectoryPath + ".held");
                File.WriteAllText(state.ShardDirectoryPath, "block shard write");
                try { await ExpectStorageFault(Apply); }
                finally
                {
                    File.Delete(state.ShardDirectoryPath);
                    Directory.Move(state.ShardDirectoryPath + ".held", state.ShardDirectoryPath);
                }
                Check(replace ? ReferenceEquals(original, games[key]) : !games.ContainsKey(key),
                    $"{kind}/{replace} does not publish an uncommitted roster");

                File.Move(store.Path, store.Path + ".held");
                Directory.CreateDirectory(store.Path);
                try { await ExpectStorageFault(Apply); }
                finally
                {
                    Directory.Delete(store.Path);
                    File.Move(store.Path + ".held", store.Path);
                }
                committedIdentity = games[key].UniverseId;
            }

            var restarted = new ConcurrentDictionary<string, OpenTwGame>((await state.LoadOrCreateDemoAsync()).Games);
            var reopened = AdminControlStore.Load(statePath);
            Check(restarted[key].UniverseId == committedIdentity && restarted[key].RosterOperationId == id &&
                !reopened.WasOperationSuccessful(id), $"{kind}/{replace} restart finds the committed job receipt without an audit");
            await using var restartSaves = new GameStateSaveCoordinator(state, restarted);
            var recovery = new RuntimeGameAdministration(restarted, restartSaves, sessions, reopened);
            await using var worker = new AdminOperationService(reopened, recovery, sessions, restartSaves);
            await WaitUntil(() => reopened.GetOperation(id).Status == AdminOperationStatus.Completed);
            Check(restarted[key].UniverseId == committedIdentity && reopened.GetRevision(key) == 2 &&
                reopened.GetActivity().Count(entry => entry.Action == audit && entry.OperationId == id) == 1,
                $"{kind}/{replace} repairs audit and revision once without recreating the universe");
        }
    }

    private static async Task ExpectStorageFault(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return; }
        throw new InvalidOperationException("Expected injected storage fault.");
    }

    private static async Task InterruptedRemovalRecoversAudit(string root)
    {
        var statePath = Path.Combine(root, "remove.json");
        var state = new JsonGameStateStore(statePath);
        var target = OpenTwGame.CreateDemo();
        var games = new ConcurrentDictionary<string, OpenTwGame>();
        games[target.Key] = target;
        games["B"] = OpenTwGame.RestoreSnapshot(target.CaptureSnapshot() with { Key = "B" });
        var store = AdminControlStore.Load(statePath);
        var artifact = Path.Combine(root, "protected.game.json");
        var now = DateTimeOffset.UtcNow;
        var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
        await using (var saves = new GameStateSaveCoordinator(state, games))
        {
            await saves.FlushAsync(target.Key, CancellationToken.None);
            await saves.FlushAsync("B", CancellationToken.None);
            await saves.WriteGameSnapshotAsync(artifact, target.Key, CancellationToken.None);
            var hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(artifact)));
            await store.AddOperationAsync(new("interrupted-removal", AdminOperationKind.Remove, target.Key, "review",
                AdminOperationStatus.Generating, 65, "interrupted", now, now, AdminOperationTiming.Now,
                null, false, false, true, JsonSerializer.SerializeToElement(new AdminRemoveGameOperationRequest(target.Key, target.Name)),
                ProtectionArtifactPath: artifact, ProtectionArtifactSha256: hash, TargetUniverseId: target.UniverseId),
                CancellationToken.None);
            var control = await File.ReadAllBytesAsync(store.Path);
            File.Delete(store.Path);
            Directory.CreateDirectory(store.Path);
            try
            {
                var admin = new RuntimeGameAdministration(games, saves, sessions, store);
                try
                {
                    await admin.RemoveAsync(target.Key, target.Key, CancellationToken.None, "review", "interrupted-removal");
                    throw new InvalidOperationException("Expected the control write to fail.");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            finally
            {
                Directory.Delete(store.Path);
                await File.WriteAllBytesAsync(store.Path, control);
            }
        }

        var loaded = await state.LoadOrCreateDemoAsync();
        var restarted = new ConcurrentDictionary<string, OpenTwGame>(loaded.Games);
        Check(!restarted.ContainsKey(target.Key) && restarted.ContainsKey("B"),
            "roster checkpoint survives failed removal audit write");
        var controlAfterRestart = AdminControlStore.Load(statePath);
        await using var restartSaves = new GameStateSaveCoordinator(state, restarted);
        var recovery = new RuntimeGameAdministration(restarted, restartSaves, sessions, controlAfterRestart);
        await using var operations = new AdminOperationService(controlAfterRestart, recovery, sessions, restartSaves);
        await WaitUntil(() => controlAfterRestart.GetOperation("interrupted-removal").Status == AdminOperationStatus.Completed);
        Check(controlAfterRestart.GetRevision(target.Key) == 2 &&
            controlAfterRestart.GetActivity().Count(entry => entry.Action == "game.removed") == 1,
            "restart repairs the missing removal audit and revision once");
    }

    private static async Task RestoredUniverseRejectsStaleRemoval(string root)
    {
        var path = Path.Combine(root, "restored-roster.json");
        var original = OpenTwGame.CreateDemo();
        var replacement = OpenTwGame.CreateDemo();
        var games = new ConcurrentDictionary<string, OpenTwGame>();
        games[replacement.Key] = replacement;
        var store = AdminControlStore.Load(path);
        var now = DateTimeOffset.UtcNow;
        await store.AddOperationAsync(new("stale-removal", AdminOperationKind.Remove, original.Key, "review",
            AdminOperationStatus.Queued, 0, "queued", now, now, AdminOperationTiming.Now,
            null, false, true, false, JsonSerializer.SerializeToElement(new AdminRemoveGameOperationRequest(original.Key, original.Name)),
            TargetUniverseId: original.UniverseId), CancellationToken.None);
        await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(path), games);
        var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
        var administration = new RuntimeGameAdministration(games, saves, sessions, store);
        await using var operations = new AdminOperationService(store, administration, sessions, saves);
        await WaitUntil(() => store.GetOperation("stale-removal").Status == AdminOperationStatus.Failed);
        Check(ReferenceEquals(games[original.Key], replacement) && store.GetRevision(original.Key) == 1 &&
            store.GetOperation("stale-removal").Error!.Contains("target universe"),
            "stale removal cannot change a restored universe with the same key and name");
    }

    private static async Task RestartRecoveryWaitsForStorage(string root,
        ConcurrentDictionary<string, OpenTwGame> games, GameStateSaveCoordinator saves,
        AdminSessionRegistry sessions)
    {
        var store = AdminControlStore.Load(Path.Combine(root, "restart.json"));
        var now = DateTimeOffset.UtcNow;
        var malformed = new AdminOperationRecord("bad-request", AdminOperationKind.Create, "Z", "review",
            AdminOperationStatus.Generating, 55, "interrupted", now, now, AdminOperationTiming.Now,
            null, false, false, true, JsonSerializer.SerializeToElement("invalid create request"));
        await store.AddOperationAsync(malformed, CancellationToken.None);
        await store.AddOperationAsync(malformed with
        {
            Id = "missing-configuration",
            Request = JsonSerializer.SerializeToElement(new { })
        }, CancellationToken.None);
        var configuration = new AdminGameConfiguration("C", "Restart recovery",
            new UniverseGenerationSettings(SectorCount: 32, AlienRaces: []), GameplayRuleSettings.Default);
        await store.AddOperationAsync(malformed with
        {
            Id = "after-restart",
            GameKey = "C",
            Status = AdminOperationStatus.Queued,
            CanCancel = true,
            PointOfNoReturn = false,
            Request = JsonSerializer.SerializeToElement(new AdminCreateOperationRequest(configuration))
        }, CancellationToken.None);
        File.Delete(store.Path);
        Directory.CreateDirectory(store.Path);
        var recoveredAdministration = new RuntimeGameAdministration(games, saves, sessions, store);
        await using var operations = new AdminOperationService(store, recoveredAdministration, sessions, saves);
        try
        {
            await Task.Delay(100);
            var worker = (Task)typeof(AdminOperationService).GetField("_worker", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(operations)!;
            Check(!worker.IsFaulted, "restart reconciliation waits for control storage instead of killing the worker");
        }
        finally { Directory.Delete(store.Path); }
        await WaitUntil(() => store.GetOperation("after-restart").Status == AdminOperationStatus.Completed);
        Check(store.GetOperation("bad-request").Status == AdminOperationStatus.Failed &&
            store.GetOperation("missing-configuration").Status == AdminOperationStatus.Failed && games.ContainsKey("C"),
            "malformed interrupted operation fails independently while later recovered jobs execute");
    }

    private static async Task DurableReceiptWinsOverCompletionWriteFailure(string root,
        ConcurrentDictionary<string, OpenTwGame> games, GameStateSaveCoordinator saves,
        AdminSessionRegistry sessions)
    {
        var store = AdminControlStore.Load(Path.Combine(root, "receipt.json"));
        var administration = new RuntimeGameAdministration(games, saves, sessions, store);
        await using var operations = new AdminOperationService(store, administration, sessions, saves);
        var now = DateTimeOffset.UtcNow;
        await store.AddOperationAsync(new("receipt", AdminOperationKind.Rebang, "A", "review",
            AdminOperationStatus.Generating, 55, "interrupted completion", now, now, AdminOperationTiming.Now,
            null, false, false, true, JsonSerializer.SerializeToElement(new { })), CancellationToken.None);
        await store.RecordMutationAsync("review", "game.rebanged", "A", ["configuration"],
            "game.rebanged", null, "receipt", CancellationToken.None);
        var recordFailure = typeof(AdminOperationService).GetMethod("FailAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        await (Task)recordFailure.Invoke(operations,
            ["receipt", new IOException("completion status write failed"), CancellationToken.None])!;
        Check(store.GetOperation("receipt").Status == AdminOperationStatus.Completed &&
            !store.GetActivity().Any(entry => entry.OperationId == "receipt" && entry.Outcome == "failed"),
            "a durable operation success receipt wins over a later completion bookkeeping failure");
    }

    private static async Task WaitUntil(Func<bool> ready)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!ready()) await Task.Delay(10, timeout.Token);
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
