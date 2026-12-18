using System.Collections.Concurrent;
using System.Reflection;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminConfigurationRecoveryTests
{
    public static async Task RunAsync()
    {
        await FailedIntentDoesNotChangeGame();
        await RecoverFailedConfiguration(controlFailure: false);
        await RecoverFailedConfiguration(controlFailure: true);
        await RecoverPreparedIntentOnWorkerStartup();
        await WorkerRetriesPendingConfiguration();
        await RecoveryRejectsAnotherUniverse();
        await ConfigurationInputsAreOwnedBeforeWaiting();
        await CanceledConfigurationRetainsRecoveryIntent();
    }

    private static async Task FailedIntentDoesNotChangeGame()
    {
        var root = NewRoot();
        try
        {
            var game = OpenTwGame.CreateGenerated("A", "Original", Settings);
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games[game.Key] = game;
            var store = AdminControlStore.Load(Path.Combine(root, "state.json"));
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(store.GameplayStatePath), games);
            var administration = Administration(games, saves, store);
            Directory.CreateDirectory(store.Path);
            try
            {
                await Expect<IOException>(() => administration.UpdateSettingsAsync("A",
                    new("Not applied", null, game.GameplayRules), CancellationToken.None));
                Check(game.Name == "Original" && !store.HasPendingConfiguration("A") && store.GetRevision("A") == 1,
                    "configuration intent must commit before any live game change");
            }
            finally { Directory.Delete(store.Path); }
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task RecoverFailedConfiguration(bool controlFailure)
    {
        var root = NewRoot();
        var clock = new HookClock();
        try
        {
            var game = OpenTwGame.CreateGenerated("A", "Original", Settings, clock);
            var player = game.Join("Recovery Pilot");
            player.Credits = 123;
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games[game.Key] = game;
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            var store = AdminControlStore.Load(state.StatePath);
            await using var saves = new GameStateSaveCoordinator(state, games);
            var administration = Administration(games, saves, store);
            var blocked = controlFailure ? store.Path : state.StatePath;
            void Block()
            {
                File.Move(blocked, blocked + ".held");
                Directory.CreateDirectory(blocked);
            }
            clock.OnRead = () => { if (game.Name == "Revised") { clock.OnRead = null; Block(); } };
            var revised = game.GameplayRules with { UnlimitedTurns = false, TurnsPerDay = 100 };
            try
            {
                await Expect<IOException>(() => administration.UpdateSettingsAsync("A",
                    new("Revised", null, revised), CancellationToken.None, expectedRevision: 1));
                Check(game.Name == "Revised" && player.Turns == 100 && store.HasPendingConfiguration("A"),
                    "failed configuration persistence retains a private recoverable intent");
                await Expect<InvalidOperationException>(() => Task.FromResult(new AdminConfigurationApi(administration, store).Get("A")));
                await Expect<InvalidOperationException>(() => administration.UpdateSettingsAsync("A",
                    new("Stale overwrite", null, game.GameplayRules), CancellationToken.None, expectedRevision: 1));
                await Expect<InvalidOperationException>(() => administration.RemoveAsync("A", "A", CancellationToken.None));
                Check(game.Name == "Revised" && games.ContainsKey("A"),
                    "pending durability blocks stale drafts and destructive replacement");
                player.Turns = 93;
                player.Credits = 777;
            }
            finally
            {
                clock.OnRead = null;
                Directory.Delete(blocked);
                File.Move(blocked + ".held", blocked);
            }

            var recoveredStore = AdminControlStore.Load(state.StatePath);
            Check(recoveredStore.HasPendingConfiguration("A"), "configuration intent survives reloading the control file");
            Check((await state.LoadOrCreateDemoAsync()).Games["A"].UniverseId == game.UniverseId,
                "configuration intent identifies a durable universe even before its first prior checkpoint");
            var recovery = Administration(games, saves, recoveredStore);
            await recovery.RecoverPendingAdministrationAsync(CancellationToken.None);
            await recovery.RecoverPendingAdministrationAsync(CancellationToken.None);
            var document = new AdminConfigurationApi(recovery, recoveredStore).Get("A");
            Check(document.Revision == 2 && document.Configuration.Name == "Revised" &&
                !recoveredStore.HasPendingConfiguration("A") && recoveredStore.GetActivity().Count == 1,
                "configuration recovery commits exactly one revision and success event");
            var persisted = (await state.LoadOrCreateDemoAsync()).Games["A"].CaptureSnapshot().Players.Single();
            Check(ReferenceEquals(games["A"], game) && player.Turns == 93 && player.Credits == 777 &&
                persisted.Turns == 93 && persisted.Credits == 777,
                "configuration recovery preserves gameplay since the edit without replaying turn grants");
            await Expect<AdminRevisionConflictException>(() => recovery.UpdateSettingsAsync("A",
                new("Stale overwrite", null, revised), CancellationToken.None, expectedRevision: 1));
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task RecoverPreparedIntentOnWorkerStartup()
    {
        var root = NewRoot();
        try
        {
            var game = OpenTwGame.CreateGenerated("A", "Original", Settings);
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            await state.SaveAsync([game]);
            var store = AdminControlStore.Load(state.StatePath);
            await store.BeginConfigurationAsync(new("prepared", game.Key, game.UniverseId, "review", ["name"],
                new("Recovered startup", game.GenerationSettings, game.GameplayRules, game.RefitPrices, game.UndergroundPassword)),
                CancellationToken.None);
            var loaded = await state.LoadOrCreateDemoAsync();
            var games = new ConcurrentDictionary<string, OpenTwGame>(loaded.Games);
            store = AdminControlStore.Load(state.StatePath);
            await using var saves = new GameStateSaveCoordinator(state, games);
            var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
            var administration = new RuntimeGameAdministration(games, saves, sessions, store);
            await using var operations = new AdminOperationService(store, administration, sessions, saves);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (store.HasPendingConfiguration("A")) await Task.Delay(10, timeout.Token);
            Check(store.GetRevision("A") == 2 && games["A"].Name == "Recovered startup" &&
                (await state.LoadOrCreateDemoAsync()).Games["A"].Name == "Recovered startup",
                "administration startup replays a durable configuration intent prepared before a crash");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task WorkerRetriesPendingConfiguration()
    {
        var root = NewRoot();
        var clock = new HookClock();
        try
        {
            var game = OpenTwGame.CreateGenerated("A", "Original", Settings, clock);
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games["A"] = game;
            var state = new JsonGameStateStore(Path.Combine(root, "state.json"));
            var store = AdminControlStore.Load(state.StatePath);
            await using var saves = new GameStateSaveCoordinator(state, games);
            var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
            var administration = new RuntimeGameAdministration(games, saves, sessions, store);
            await using var operations = new AdminOperationService(store, administration, sessions, saves);
            clock.OnRead = () =>
            {
                if (game.Name != "Automatic recovery") return;
                clock.OnRead = null;
                File.Move(store.Path, store.Path + ".held");
                Directory.CreateDirectory(store.Path);
            };
            try
            {
                await Expect<IOException>(() => administration.UpdateSettingsAsync("A",
                    new("Automatic recovery", null, game.GameplayRules), CancellationToken.None));
                await Task.Delay(100);
                Check(store.HasPendingConfiguration("A"), "failed live configuration remains pending while storage is unavailable");
            }
            finally
            {
                clock.OnRead = null;
                Directory.Delete(store.Path);
                File.Move(store.Path + ".held", store.Path);
            }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (store.HasPendingConfiguration("A")) await Task.Delay(10, timeout.Token);
            Check(store.GetRevision("A") == 2 && game.Name == "Automatic recovery",
                "idle administration worker automatically completes pending configuration when storage recovers");

        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task RecoveryRejectsAnotherUniverse()
    {
        var root = NewRoot();
        try
        {
            var game = OpenTwGame.CreateGenerated("A", "Original", Settings);
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games["A"] = game;
            var store = AdminControlStore.Load(Path.Combine(root, "state.json"));
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(store.GameplayStatePath), games);
            var administration = Administration(games, saves, store);
            await store.BeginConfigurationAsync(new("wrong-universe", "A", Guid.NewGuid(), "review", ["name"],
                new("Wrong universe", game.GenerationSettings, game.GameplayRules, game.RefitPrices, game.UndergroundPassword)),
                CancellationToken.None);
            await Expect<InvalidDataException>(() => administration.RecoverPendingAdministrationAsync(CancellationToken.None));
            Check(game.Name == "Original" && store.GetRevision("A") == 1 && store.HasPendingConfiguration("A"),
                "configuration recovery refuses an intent belonging to another universe");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task ConfigurationInputsAreOwnedBeforeWaiting()
    {
        var root = NewRoot();
        try
        {
            var game = OpenTwGame.CreateGenerated("A", "Original", Settings);
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games["A"] = game;
            var store = AdminControlStore.Load(Path.Combine(root, "state.json"));
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(store.GameplayStatePath), games);
            var administration = Administration(games, saves, store);
            var gate = (SemaphoreSlim)typeof(RuntimeGameAdministration).GetField("_mutationLock", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(administration)!;
            var schedule = new[] { new DailyAccessScheduleEntry(0, GameAccessMode.Multiplayer) };
            var paths = new[] { "gameplayRules.accessSchedule" };
            await gate.WaitAsync();
            Task update;
            try
            {
                update = administration.UpdateSettingsAsync("A", new("Owned input", null,
                    game.GameplayRules with { AccessSchedule = schedule }), CancellationToken.None, changedPaths: paths);
                schedule[0] = new(0, GameAccessMode.Closed);
                paths[0] = "caller changed this";
            }
            finally { gate.Release(); }
            await update;
            Check(game.GameplayRules.AccessSchedule![0].Mode == GameAccessMode.Multiplayer &&
                store.GetActivity().Single().ChangedPaths.Single() == "gameplayRules.accessSchedule",
                "administration owns configuration inputs and changed paths before awaiting its mutation lock");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task CanceledConfigurationRetainsRecoveryIntent()
    {
        var root = NewRoot();
        var clock = new HookClock();
        try
        {
            using var canceled = new CancellationTokenSource();
            var game = OpenTwGame.CreateGenerated("A", "Original", Settings, clock);
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games["A"] = game;
            var store = AdminControlStore.Load(Path.Combine(root, "state.json"));
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(store.GameplayStatePath), games);
            var administration = Administration(games, saves, store);
            clock.OnRead = () => { if (game.Name == "Canceled response") canceled.Cancel(); };
            await Expect<OperationCanceledException>(() => administration.UpdateSettingsAsync("A",
                new("Canceled response", null, game.GameplayRules), canceled.Token));
            clock.OnRead = null;
            Check(store.HasPendingConfiguration("A"), "cancellation after configuration preparation retains the durable intent");
            await administration.RecoverPendingAdministrationAsync(CancellationToken.None);
            Check(store.GetRevision("A") == 2 && game.Name == "Canceled response" && !store.HasPendingConfiguration("A"),
                "an interrupted configuration response recovers without a stale revision or repeated mutation receipt");
        }
        finally { Directory.Delete(root, true); }
    }

    private static UniverseGenerationSettings Settings => new(SectorCount: 32, Seed: 1, AlienRaces: []);
    private static string NewRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), "opentw-config-recovery-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static RuntimeGameAdministration Administration(ConcurrentDictionary<string, OpenTwGame> games,
        GameStateSaveCoordinator saves, AdminControlStore store) =>
        new(games, saves, new AdminSessionRegistry((_, _, _) => Task.CompletedTask), store);

    private static async Task Expect<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private sealed class HookClock : TimeProvider
    {
        public Action? OnRead { get; set; }
        public override DateTimeOffset GetUtcNow()
        {
            OnRead?.Invoke();
            return DateTimeOffset.UtcNow;
        }
    }
}
