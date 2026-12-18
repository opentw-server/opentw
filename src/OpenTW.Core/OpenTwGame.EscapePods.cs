namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private ShipClassDefinition ResolveEscapePodClass(string destroyedShipType)
    {
        // Gold reads SHIPD +0x151 from the lost hull. Classic/MBBS use class 0.
        var category = _gameplayRules.Variant == OpenTwVariant.Gold
            ? FindShipClass(destroyedShipType)?.EscapePodCategoryNumber ?? 0
            : 0;
        return ShipCatalog.FirstOrDefault(ship => GetShipCategoryNumber(ship) == category)
            ?? ShipCatalog.FirstOrDefault(ship => GetShipCategoryNumber(ship) == 0)
            // Native catalogs predating legacy category IDs may have no class 0.
            ?? ShipCatalog.First(ship => ship.IsEscapePod);
    }

    private PlayerShipState CreateEscapePodShip(
        PlayerState player, int shipId, string destroyedShipType, long sectorId)
    {
        var podClass = ResolveEscapePodClass(destroyedShipType);
        var loadout = OpenTwFormulas.CalculateEscapePodLoadout(podClass.MaxFighters, podClass.MaxShields);
        return new PlayerShipState(shipId, player.Name + "Pod", podClass.Name, sectorId)
        {
            Holds = Math.Min(podClass.StartHolds, podClass.MaxHolds),
            MaxHolds = podClass.MaxHolds,
            Fighters = loadout.Fighters,
            MaxFighters = podClass.MaxFighters,
            MaxFightersPerAttack = podClass.MaxFightersPerAttack,
            OffensiveOdds = podClass.OffensiveOdds,
            DefensiveOdds = podClass.DefensiveOdds,
            TurnsPerWarp = podClass.TurnsPerWarp,
            Shields = loadout.Shields,
            MaxShields = podClass.MaxShields,
            CanLandOnPlanets = podClass.CanLandOnPlanets,
            HasEscapePod = podClass.HasEscapePod,
            IsEscapePod = podClass.IsEscapePod,
            HasInterdictorGenerator = podClass.HasInterdictorGenerator,
            InterdictorActive = false,
            TransportRange = podClass.TransportRange
        };
    }
}
