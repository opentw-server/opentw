using System.Reflection;
using OpenTW.Core;

internal static class AlienFighterDeploymentTests
{
    public static void Run()
    {
        var game = OpenTwGame.CreateDemo(randomNext: (_, maximum) => maximum - 1);
        var alien = game.Join("Territory fixture");
        alien.IsAlien = true;
        alien.AlienRaceName = "Ferrengi";
        alien.Fighters = alien.MaxFighters = 8000;
        alien.AlienMoveCounter = 4;
        alien.AlienHomeSectorId = 12;
        alien.AlienHomeSpaceSectorIds.Add(12);
        var roaming = new Sector(11, "Uncharted space", []);
        var home = new Sector(12, "Uncharted space", []);
        Invoke(game, "ResolveAlienFighterOperations", alien, roaming, DateTimeOffset.UtcNow, true);
        Check(roaming.Fighters == 0 && alien.Fighters == 8000, "Roaming movement must not seed fighters.");

        Invoke(game, "ReplaceDefeatedSectorGridWithAlienFighters", alien, roaming, 1500L);
        Check(roaming.Fighters == 0 && alien.Fighters == 8000, "Combat must not seed a roaming grid.");
        Invoke(game, "ReplaceDefeatedSectorGridWithAlienFighters", alien, home, 1500L);
        Check(home.Fighters == 1500 && alien.Fighters == 6500 &&
            home.FighterOwnerAlienId == alien.Id && home.FighterDisposition == "Offensive",
            "Territorial defense must retain its fighter placement and cost.");
        Console.WriteLine("PASS aliens do not seed roaming grids through movement or combat; home defense still works");

        var trader = game.Join("Grid owner");
        game.TryGetSector(11, out var existingSector);
        var contested = existingSector!;
        contested.Fighters = 3;
        contested.FighterOwnerPlayerId = trader.Id;
        contested.FighterDisposition = "Defensive";
        alien.AlienHomeSpaceSectorIds.Add(contested.Id);
        var profile = OpenTwGame.GetAlienBehaviorProfile("Ferrengi") with
        {
            FortifiesHomeSpace = true,
            FortifiesHomeworld = false
        };
        Invoke(game, "TryFortifyAlienTerritory", alien, contested, profile);
        Check(contested.Fighters == 3 && contested.FighterOwnerPlayerId == trader.Id &&
            contested.FighterDisposition == "Defensive" && alien.Fighters == 6500,
            "Routine fortification must not overwrite an occupied fighter grid or spend fighters.");

        contested.Fighters = 0;
        contested.FighterOwnerPlayerId = null;
        Invoke(game, "TryFortifyAlienTerritory", alien, contested, profile);
        Check(contested.Fighters == 250 && contested.FighterOwnerAlienId == alien.Id &&
            alien.Fighters == 6250, "An empty territorial sector can still be fortified.");
        Console.WriteLine("PASS routine alien fortification preserves occupied grids and fills empty territory");
        Check(Invoke(game, "FindAlienClassZeroMaintenanceSector", alien) is null,
            "If Sol is the only Class 0 port, there is no alien maintenance port.");
        game.TryGetSector(1, out var terra);
        alien.AlienRaceName = "Ascian Wanderer";
        alien.CurrentSectorId = 1;
        alien.AlienTargetSectorId = null;
        Check(!Equals(AlienAiMode.Trade, Invoke(game, "SelectAlienAiMode", alien, terra!)),
            "An alien passing through Terra must not stay to trade at Sol.");

        var snapshot = game.CaptureSnapshot();
        var sol = snapshot.Sectors.Single(sector => sector.Id == 1).Port!;
        snapshot = snapshot with
        {
            Sectors = snapshot.Sectors.Select(sector => sector.Id switch
            {
                7 => sector with { Port = sol with { Name = "Rylos" } },
                12 => sector with { Port = sol with { Name = "Alpha Centauri" } },
                _ => sector
            }).ToArray()
        };
        foreach (var pick in new[] { 0, 1 })
        {
            var restored = OpenTwGame.RestoreSnapshot(snapshot, randomNext: (min, max) =>
                max - min == 2 ? min + pick : min);
            alien.CurrentSectorId = 2;
            alien.AlienTargetSectorId = null;
            var expected = pick == 0 ? 7L : 12L;
            Check(Equals(expected, Invoke(restored, "FindAlienClassZeroMaintenanceSector", alien)),
                "Alien maintenance must select a secondary port, even with Sol adjacent.");
            alien.AlienTargetSectorId = expected == 7 ? 12 : 7;
            Check(Equals(alien.AlienTargetSectorId, Invoke(restored, "FindAlienClassZeroMaintenanceSector", alien)),
                "An alien en route must not switch maintenance ports on subsequent ticks.");
        }
        Console.WriteLine("PASS alien maintenance routes to either secondary Class 0 port, never Sol");
    }

    private static object? Invoke(OpenTwGame game, string name, params object[] args) =>
        typeof(OpenTwGame).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(game, args);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
