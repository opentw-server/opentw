namespace OpenTW.Core;

// Public aggregates only: no player identities, passwords, locations, or universe copy.
public sealed record GameDiscoverySnapshot(
    string Key, string Name, GameplayRuleSettings Rules, RefitPriceSettings Prices,
    UniverseGenerationSettings? Generation, int Sectors, long MaximumPorts,
    long MaximumPlanets, long MaximumAliens, DateTimeOffset LocalTime,
    DateTimeOffset StartTime, DateTimeOffset LastExternTime, DateTimeOffset LastBustClearTime,
    int AgeDays, long Players, long GoodPlayers, long Aliens, long GoodAliens,
    long Ports, long PortValue, long Planets, long Citadels, long Ships,
    long Corporations, long Fighters, long Mines);

public sealed partial class OpenTwGame
{
    public GameDiscoverySnapshot CaptureDiscoverySnapshot()
    {
        lock (_executionGate)
        {
            long ports = 0, portValue = 0, planets = 0, citadels = 0, fighters = 0, mines = 0;
            foreach (var sector in _sectors.Values)
            {
                if (sector.Port is { IsUnderConstruction: false } port)
                {
                    ports++;
                    portValue += port.TreasuryCredits;
                }
                fighters += sector.Fighters;
                mines += sector.ArmidMines + sector.LimpetMines;
                for (var index = 0; index < sector.Planets.Count; index++)
                {
                    planets++;
                    var inventory = sector.GetPlanetInventoryAt(index);
                    if (inventory.CitadelLevel > 0) citadels++;
                    fighters += inventory.Fighters;
                }
            }

            long players = 0, goodPlayers = 0, aliens = 0, goodAliens = 0, ships = 0;
            lock (_playerRegistrationLock)
            {
                foreach (var player in _players.Values)
                {
                    if (player.IsEliminated) continue;
                    if (player.IsAlien)
                    {
                        aliens++;
                        if (player.Alignment >= 0) goodAliens++;
                    }
                    else
                    {
                        players++;
                        if (player.Alignment >= 0) goodPlayers++;
                    }
                    foreach (var ship in player.Ships.Values)
                    {
                        ships++;
                        fighters += ship.Id == player.ShipId ? player.Fighters : ship.Fighters;
                    }
                }
            }

            var generation = GenerationSettings;
            return new GameDiscoverySnapshot(
                Key, Name, _gameplayRules, RefitPrices, generation, _sectors.Count,
                generation is null ? ports : Math.Max(ports, (long)generation.SectorCount * generation.PortPercent / 100),
                generation is null ? planets : Math.Max(planets, generation.ResolveMaximumPlanetCount(_sectors.Count)),
                _alienRaceDefinitions.Sum(race => (long)race.Behavior.MaximumPopulation),
                GetStellarLocalNow(), GetStellarLocalTime(_createdAtUtc),
                GetStellarLocalTime(_lastFederationExternAtUtc), GetStellarLocalTime(_lastPortBustClearAtUtc),
                GameAgeDays, players, goodPlayers, aliens, goodAliens, ports, portValue,
                planets, citadels, ships, _corporations.Count, fighters, mines);
        }
    }
}
