namespace OpenTW.Core;

public sealed record OpenTwPlayerRankingSnapshot(
    Guid PlayerId,
    string PlayerName,
    int CorporationNumber,
    string CorporationName,
    bool IsOnline,
    long TotalCredits,
    long TotalFighters,
    long TotalColonists,
    long Experience,
    long Alignment = 0,
    long SectorId = 0,
    string ShipName = "",
    string ShipType = "",
    long ShipFighters = 0,
    int SectorsGridded = 0,
    long SharedCorporationCredits = 0,
    long SharedCorporationFighters = 0,
    string RankTitle = "",
    bool IsShipDestroyed = false);

public sealed record OpenTwCorporationRankingSnapshot(
    int CorporationNumber,
    string CorporationName,
    IReadOnlyList<string> MemberNames,
    long TotalCredits,
    long TotalFighters,
    long TotalColonists,
    long Experience,
    int SectorsGridded = 0);

public sealed record OpenTwGameRankingSnapshot(
    string Key,
    string Name,
    DateTimeOffset CapturedAtUtc,
    GameAccessMode AccessMode,
    IReadOnlyList<OpenTwPlayerRankingSnapshot> Players,
    IReadOnlyList<OpenTwCorporationRankingSnapshot> Corporations);

public sealed partial class OpenTwGame
{
    public OpenTwGameRankingSnapshot CaptureRankings(bool includeClosed = false)
    {
        lock (_executionGate)
        {
            var accessMode = ResolveAccessScheduleState().CurrentMode;
            if (!includeClosed && accessMode == GameAccessMode.Closed)
            {
                return new OpenTwGameRankingSnapshot(
                    Key,
                    Name,
                    _timeProvider.GetUtcNow(),
                    accessMode,
                    [],
                    []);
            }

            PlayerState[] players;
            lock (_playerRegistrationLock)
            {
                players = _players.Values
                    .Where(player =>
                        !player.IsObserver &&
                        !player.IsAlien)
                    .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(player => player.Id)
                    .ToArray();
                foreach (var player in players)
                {
                    SyncCurrentShip(player);
                }
            }

            if (players.Length == 0)
            {
                return new OpenTwGameRankingSnapshot(
                    Key,
                    Name,
                    _timeProvider.GetUtcNow(),
                    accessMode,
                    [],
                    []);
            }

            CorporationState[] corporations;
            lock (_corporations)
            {
                corporations = _corporations.Values
                    .OrderBy(corporation => corporation.Number)
                    .ToArray();
            }

            var corporationNames = corporations.ToDictionary(
                corporation => corporation.Number,
                corporation => corporation.Name);
            var playerTotals = players.ToDictionary(
                player => player.Id,
                player => new RankingAccumulator
                {
                    Credits = AddPositive(Math.Max(0, player.Credits), player.BankCredits),
                    Fighters = SumPositive(player.Ships.Values
                        .Where(ship => !player.IsEliminated || ship.Id != player.ShipId)
                        .Select(ship => ship.Fighters)),
                    Colonists = SumPositive(player.Ships.Values
                        .Where(ship => !player.IsEliminated || ship.Id != player.ShipId)
                        .Select(ship => (long)ship.Colonists)),
                    Experience = player.Experience
                });
            var corporateAssets = new Dictionary<int, RankingAccumulator>();
            var personalGrid = players.ToDictionary(player => player.Id, _ => new HashSet<long>());
            var corporateGrid = new Dictionary<int, HashSet<long>>();
            foreach (var sector in _sectors.Values)
            {
                if (sector.Fighters > 0)
                {
                    if (sector.FighterOwnerPlayerId is { } playerId &&
                        playerTotals.TryGetValue(playerId, out var personalFighters))
                    {
                        personalFighters.Fighters = AddPositive(personalFighters.Fighters, sector.Fighters);
                        personalGrid[playerId].Add(sector.Id);
                    }
                    else if (sector.FighterOwnerCorporationNumber is { } corporationNumber &&
                        corporationNumber > 0)
                    {
                        Corporate(corporateAssets, corporationNumber).Fighters =
                            AddPositive(Corporate(corporateAssets, corporationNumber).Fighters, sector.Fighters);
                        if (!corporateGrid.TryGetValue(corporationNumber, out var grid))
                            corporateGrid[corporationNumber] = grid = [];
                        grid.Add(sector.Id);
                    }
                }

                for (var index = 0; index < sector.Planets.Count; index++)
                {
                    var inventory = sector.GetPlanetInventoryAt(index);
                    var planetCredits = Math.Max(0, inventory.TreasuryCredits);
                    var planetFighters = Math.Max(0, inventory.Fighters);
                    var planetColonists = SumPositive([
                        inventory.FuelOreColonists,
                        inventory.OrganicsColonists,
                        inventory.EquipmentColonists
                    ]);
                    var ownerName = inventory.OwnerName.Trim();
                    var ownership = inventory.Ownership ?? InferLegacyPlanetOwnership(ownerName);
                    if (ownership.Kind == PlanetOwnerKind.Corporation)
                    {
                        var totals = Corporate(corporateAssets, ownership.CorporationNumber);
                        totals.Credits = AddPositive(totals.Credits, planetCredits);
                        totals.Fighters = AddPositive(totals.Fighters, planetFighters);
                        totals.Colonists = AddPositive(totals.Colonists, planetColonists);
                    }
                    else if (ownership.Kind == PlanetOwnerKind.Trader &&
                        playerTotals.TryGetValue(ownership.PlayerId, out var totals))
                    {
                        totals.Credits = AddPositive(totals.Credits, planetCredits);
                        totals.Fighters = AddPositive(totals.Fighters, planetFighters);
                        totals.Colonists = AddPositive(totals.Colonists, planetColonists);
                    }
                }
            }

            var playerRankings = players
                .Select(player =>
                {
                    var totals = playerTotals[player.Id];
                    return new OpenTwPlayerRankingSnapshot(
                        player.Id,
                        player.Name,
                        player.CorporationNumber,
                        corporationNames.GetValueOrDefault(
                            player.CorporationNumber,
                            player.CorporationNumber > 0 ? $"Corporation {player.CorporationNumber}" : string.Empty),
                        !player.IsEliminated && player.IsOnline,
                        totals.Credits,
                        totals.Fighters,
                        totals.Colonists,
                        totals.Experience,
                        player.Alignment,
                        player.CurrentSectorId,
                        player.IsEliminated ? string.Empty : player.ShipName,
                        player.IsEliminated ? "# Ship Destroyed #" : player.ShipType,
                        player.IsEliminated ? 0 : player.Fighters,
                        personalGrid[player.Id].Union(corporateGrid.GetValueOrDefault(player.CorporationNumber) ?? []).Count(),
                        corporateAssets.GetValueOrDefault(player.CorporationNumber)?.Credits ?? 0,
                        corporateAssets.GetValueOrDefault(player.CorporationNumber)?.Fighters ?? 0,
                        GetOnlineRankTitle(player),
                        player.IsEliminated);
                })
                .ToArray();

            var corporationRankings = playerRankings
                .Where(player => player.CorporationNumber > 0)
                .GroupBy(player => player.CorporationNumber)
                .Select(group =>
                {
                    var totals = new RankingAccumulator();
                    foreach (var member in group)
                    {
                        totals.Credits = AddPositive(totals.Credits, member.TotalCredits);
                        totals.Fighters = AddPositive(totals.Fighters, member.TotalFighters);
                        totals.Colonists = AddPositive(totals.Colonists, member.TotalColonists);
                        totals.Experience = AddSigned(totals.Experience, member.Experience);
                    }
                    if (corporateAssets.TryGetValue(group.Key, out var assets))
                    {
                        totals.Credits = AddPositive(totals.Credits, assets.Credits);
                        totals.Fighters = AddPositive(totals.Fighters, assets.Fighters);
                        totals.Colonists = AddPositive(totals.Colonists, assets.Colonists);
                    }
                    return new OpenTwCorporationRankingSnapshot(
                        group.Key,
                        corporationNames.GetValueOrDefault(group.Key, $"Corporation {group.Key}"),
                        group.Select(member => member.PlayerName)
                            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                            .ToArray(),
                        totals.Credits,
                        totals.Fighters,
                        totals.Colonists,
                        totals.Experience,
                        group.SelectMany(member => personalGrid[member.PlayerId])
                            .Union(corporateGrid.GetValueOrDefault(group.Key) ?? []).Count());
                })
                .OrderBy(corporation => corporation.CorporationName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(corporation => corporation.CorporationNumber)
                .ToArray();

            return new OpenTwGameRankingSnapshot(
                Key,
                Name,
                _timeProvider.GetUtcNow(),
                accessMode,
                playerRankings,
                corporationRankings);
        }
    }

    private static RankingAccumulator Corporate(
        IDictionary<int, RankingAccumulator> totals,
        int corporationNumber)
    {
        if (!totals.TryGetValue(corporationNumber, out var result))
        {
            result = new RankingAccumulator();
            totals[corporationNumber] = result;
        }
        return result;
    }

    private static long SumPositive(IEnumerable<long> values)
    {
        var total = 0L;
        foreach (var value in values)
        {
            total = AddPositive(total, value);
        }
        return total;
    }

    private static long AddPositive(long total, long value)
    {
        value = Math.Max(0, value);
        return total > long.MaxValue - value ? long.MaxValue : total + value;
    }

    private static long AddSigned(long total, long value)
    {
        if (value > 0 && total > long.MaxValue - value) return long.MaxValue;
        if (value < 0 && total < long.MinValue - value) return long.MinValue;
        return total + value;
    }

    private sealed class RankingAccumulator
    {
        public long Credits { get; set; }
        public long Fighters { get; set; }
        public long Colonists { get; set; }
        public long Experience { get; set; }
    }
}
