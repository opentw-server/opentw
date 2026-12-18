using System.Collections.Concurrent;
using OpenTW.Core;
using OpenTW.Data;

internal static class ExternCheckpointTests
{
    public static async Task RunAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "opentw-extern-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var clock = new ExternClock();
            var path = Path.Combine(directory, "state.json");
            var store = new JsonGameStateStore(path, clock);
            var rules = GameplayRuleSettings.Default with { MaximumPlanetsPerSector = 2 };
            var interrupt = true;
            var game = OpenTwGame.CreateDemo(clock, (min, max) =>
            {
                if (interrupt && min == 1 && max == 101)
                {
                    Directory.Move(store.ShardDirectoryPath, store.ShardDirectoryPath + ".held");
                    File.WriteAllText(store.ShardDirectoryPath, "block checkpoint");
                    interrupt = false;
                }
                return max - 1;
            }, gameplayRules: rules);
            game.TryGetSector(11, out var site);
            site!.Port = new PortInfo("Checkpoint Fixture", 7, "SSS") { ConstructionDaysRemaining = 1 };
            var supplier = site.GetPlanetInventoryAt(0);
            supplier.FuelOre = supplier.Organics = supplier.Equipment = 100;
            site.AddPlanet("(M) A", new PlanetInventory { RegistryNumber = 90 });
            site.AddPlanet("(M) B", new PlanetInventory { RegistryNumber = 91 });
            site.AddNavigationHazard(30);
            game.RequireExternCheckpoint();
            var games = new ConcurrentDictionary<string, OpenTwGame> { [game.Key] = game };
            await using (var saves = new GameStateSaveCoordinator(store, games))
            {
                await saves.FlushAsync(game.Key);
                var trader = game.Join("Checkpoint Trader");
                clock.Now = clock.Now.AddMinutes(2);
                game.Execute(trader, "I");
                Check(site.Port.ConstructionDaysRemaining == 1 && interrupt,
                    "player commands cannot bypass the durable EXTERN path");
                try
                {
                    saves.TryAdvanceMaintenance(game, CancellationToken.None);
                    throw new InvalidOperationException("Expected the EXTERN completion checkpoint to fail.");
                }
                catch (IOException) { }
                finally
                {
                    File.Delete(store.ShardDirectoryPath);
                    Directory.Move(store.ShardDirectoryPath + ".held", store.ShardDirectoryPath);
                }
                Check(supplier.FuelOre == 100 && site.Port.ConstructionDaysRemaining == 1 &&
                    site.NavigationHazardPercent == 30, "failed EXTERN disk checkpoint rolls back live effects");
            }

            var loaded = await store.LoadOrCreateDemoAsync();
            var restored = loaded.Games[game.Key];
            Check(restored.CaptureSnapshot().PendingExternAtUtc == clock.Now,
                "restart loads the durable EXTERN start marker, not a partial result");
            games[game.Key] = restored;
            await using (var saves = new GameStateSaveCoordinator(store, games))
                Check(saves.TryAdvanceMaintenance(restored, CancellationToken.None) > 0,
                    "restart retries uncommitted EXTERN");
            var completed = (await store.LoadOrCreateDemoAsync()).Games[game.Key];
            completed.TryGetSector(11, out var result);
            Check(completed.CaptureSnapshot().PendingExternAtUtc == default &&
                completed.AdvanceMaintenanceActors() == 0 &&
                result!.Port!.ConstructionDaysRemaining == 0 &&
                result.NavigationHazardPercent == 30 - rules.NavigationHazardDispersionPercent &&
                result.GetPlanetInventoryAt(0).FuelOre == 90 &&
                completed.CaptureSnapshot().DailyLogEntries.Count(entry =>
                    entry.Text.Contains("Checkpoint Fixture opened for business")) == 1,
                "EXTERN completion checkpoint survives restart with exactly one construction cost, hazard decay and journal entry");
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private sealed class ExternClock : TimeProvider
    {
        public DateTimeOffset Now = new(2054, 8, 3, 23, 59, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
