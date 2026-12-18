using System.Collections.Concurrent;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminOperationValidationTests
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-operation-validation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var game = OpenTwGame.CreateDemo();
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games[game.Key] = game;
            var path = Path.Combine(root, "state.json");
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(path), games);
            var store = AdminControlStore.Load(path);
            var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
            var administration = new RuntimeGameAdministration(games, saves, sessions, store);
            await using var operations = new AdminOperationService(store, administration, sessions, saves);
            var valid = new AdminGameConfiguration("B", "Validation",
                new UniverseGenerationSettings(SectorCount: 32, AlienRaces: []), GameplayRuleSettings.Default);
            var later = new AdminOperationOptions(AdminOperationTiming.MaintenanceWindow, DateTimeOffset.UtcNow.AddDays(1));
            var race = game.ActiveAlienRaces.First();
            var planet = OpenTwGame.DefaultPlanetClasses.First();
            var invalid = new AdminGameConfiguration[]
            {
                null!, valid with { GenerationSettings = null! }, valid with { GameplayRules = null! },
                valid with { Name = " " }, valid with { Key = " " },
                valid with { UndergroundPassword = new string('x', 26) },
                valid with { GenerationSettings = valid.GenerationSettings with { SectorCount = 0 } },
                valid with { GenerationSettings = valid.GenerationSettings with { AlienRaces = [race with { FighterFormula = null! }] } },
                valid with { GenerationSettings = valid.GenerationSettings with { AlienRaces = [race with { ShipSelection = null! }] } },
                valid with { GenerationSettings = valid.GenerationSettings with { AlienRaces = [race with { NameFile = null! }] } },
                valid with { GenerationSettings = valid.GenerationSettings with { PlanetClasses = [planet with { AnsiAssetName = null! }] } },
                valid with { GenerationSettings = valid.GenerationSettings with { PlanetClasses = [planet with { TextAssetName = null! }] } },
                valid with { GenerationSettings = valid.GenerationSettings with { ShipClasses = [OpenTwGame.DefaultShipClasses.First() with { LongRangeScanner = null! }] } }
            };
            foreach (var configuration in invalid)
            {
                await Reject(() => operations.EnqueueCreateAsync(new(configuration, later), "review", CancellationToken.None));
                if (configuration is null || !string.IsNullOrWhiteSpace(configuration.Key))
                    await Reject(() => operations.EnqueueRebangAsync(game.Key,
                        new(configuration is null ? null! : configuration with { Key = game.Key }, game.Key, game.Name, later),
                        "review", CancellationToken.None));
            }
            await Reject(() => operations.EnqueueCreateAsync(null!, "review", CancellationToken.None));
            await Reject(() => operations.EnqueueRebangAsync(game.Key, null!, "review", CancellationToken.None));
            await Reject(() => operations.EnqueueCreateAsync(new(valid,
                new((AdminOperationTiming)99)), "review", CancellationToken.None));
            await Reject(() => operations.EnqueueCreateAsync(new(valid,
                new(AdminOperationTiming.Now, DateTimeOffset.UtcNow.AddDays(1))), "review", CancellationToken.None));
            await Reject(() => operations.EnqueueCreateAsync(new(valid,
                new(AdminOperationTiming.WhenEmpty, DateTimeOffset.UtcNow.AddDays(1))), "review", CancellationToken.None));
            await Reject(() => operations.EnqueueStartOverAsync(game.Key, null!, "review", CancellationToken.None));
            await Reject(() => operations.EnqueueRemoveAsync(game.Key, null!, "review", CancellationToken.None));
            await Reject(() => operations.RescheduleRebangAsync("missing", null!, CancellationToken.None));
            await Reject(() => administration.RebangAsync(game.Key, null!, game.Key, CancellationToken.None));
            await Reject(() => administration.UpdateSettingsAsync(game.Key,
                new(game.Name, null, null!), CancellationToken.None));
            if (store.GetOperations().Count != 0 || store.GetActivity().Count != 0 || File.Exists(store.Path) ||
                !ReferenceEquals(games[game.Key], game) || games.Count != 1)
                throw new InvalidOperationException("Invalid configurations must not create operations, audit entries, or game mutations.");
            Console.WriteLine("PASS invalid admin configurations are rejected before operation admission or protection work");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task Reject(Func<Task> action)
    {
        try { await action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid configuration must produce an argument error before admission.");
    }
}
