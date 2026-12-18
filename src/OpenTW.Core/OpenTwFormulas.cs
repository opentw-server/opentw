namespace OpenTW.Core;

public enum OpenTwVariant
{
    Classic,
    Mbbs,
    Gold
}

public enum AlignmentRelationship
{
    OppositeColor,
    SameColor,
    Neutral
}

public enum PlanetClass
{
    Earth,
    Desert,
    Oceanic,
    Mountain,
    Glacial,
    Volcanic,
    VaporousGasGiant
}

public enum PlanetProductionType
{
    FuelOre,
    Organics,
    Equipment
}

public enum PortProduct
{
    FuelOre,
    Organics,
    Equipment
}

public enum GameplayAction
{
    FirstDailyLogin,
    DestroyPort,
    DestroyPlanet,
    GoodCreatesPlanet,
    NeutralCreatesPlanet,
    EvilCreatesPlanet,
    GoodJettisonsColonist,
    BreakIntoAnotherCorp,
    RewardOnEvilTrader,
    BountyOnGoodTrader
}

public enum RedTradingStrategy
{
    SoloSstFurbed,
    TeamSstFurbed,
    SoloSdtFurbed,
    TeamSdtFurbed,
    MeggaRob
}

public enum HostileSectorEntryStep
{
    NavigationHazards,
    LimpetAttach,
    ArmidMines,
    SectorQCannons,
    FighterEncounter,
    AvoidSectorOffer
}

public enum HostilePlanetLandingStep
{
    AtmosphericQCannon,
    PlanetShields,
    AtmosphericQCannonAfterShieldBreak,
    OffensiveFighters,
    DefensiveFighters
}

public enum AlienSectorEntryStep
{
    NavigationHazards,
    ArmidMines,
    SectorQCannons,
    FighterEncounter
}

public readonly record struct DensityScanInput(
    bool HasBeacon = false,
    long LimpetMines = 0,
    long Fighters = 0,
    long ArmidMines = 0,
    int NavigationHazardPercent = 0,
    int UnmannedShips = 0,
    int MannedShips = 0,
    bool HasPort = false,
    int FerrengiCapitalShips = 0,
    int Planets = 0,
    int FederationStarshipDensity = 0,
    bool HasCloakedShip = false,
    bool HasDestroyedPortDebris = false);

public readonly record struct DensityScanResult(long Density, bool Anomaly);

public readonly record struct AlignmentExperienceDelta(double Alignment, double Experience);

public readonly record struct ShipCombatDamage(
    long BattlePoints, long ShieldDamage, long FighterDamage, long AttackerLosses = 0);

public readonly record struct PlanetFighterCombatResult(long AttackerLosses, long DefenderLosses);

public readonly record struct PortCreationProfile(
    int Class,
    string ProductPattern,
    int Experience,
    int Alignment,
    int BuildTimeDays,
    long Cost);

public readonly record struct PortCombatDefense(long BattlePoints, int OddsWeight);

public readonly record struct PortUpgradeProfile(
    PortProduct Product,
    int RewardWeight,
    int CostPerUnit)
{
    public double ExperiencePerUnit => RewardWeight / 10d;

    public double AlignmentPerUnit => RewardWeight / 20d;

    public int CalculateExperience(int units) =>
        (int)(checked((long)units * RewardWeight) / 10);

    public long CalculateAlignment(int units) =>
        checked((long)units * RewardWeight) / 20;
}

public readonly record struct RedTradingEstimate(RedTradingStrategy Strategy, int ProfitPerTurn, double? BlueTurnsPerRedTurn, double AlignmentPerTurn, double ExperiencePerTurn);

public sealed record PlanetProductionProfile(
    PlanetClass Class,
    int OptimalFuelOreColonists,
    int? OptimalOrganicsColonists,
    int OptimalEquipmentColonists,
    IReadOnlyList<int> CitadelUpgradeDays,
    int? FuelOreFighterFactor,
    int? OrganicsFighterFactor,
    int? EquipmentFighterFactor,
    int MaximumFuelOre,
    int? FuelOreProductionRatio,
    int? OrganicsProductionRatio,
    int? EquipmentProductionRatio,
    int MaximumOrganics,
    int MaximumEquipment,
    long MaximumFighters);

public readonly record struct PlanetDailyProduction(
    long FuelOre,
    long Organics,
    long Equipment,
    long Fighters,
    long FighterColonistsPerUnit);

public static class OpenTwFormulas
{
    public static decimal CalculateShipResaleMultiplier(
        int portedCount,
        int killCount,
        int depreciationPercent = 100)
    {
        var conditionUse = Math.Max(0L, (long)Math.Max(0, portedCount) + (5L * Math.Max(0, killCount)) - 30L);
        var scaledConditionUse = decimal.ToInt64(decimal.Truncate(
            conditionUse * Math.Clamp(depreciationPercent, 0, 200) / 100m));
        var depreciationPoints = Math.Min(900L, scaledConditionUse + 100L);
        return (1_000L - depreciationPoints) / 1_000m;
    }

    public const long StandardPortTreasuryCredits = 2_850_000;
    public const long EquipmentBuyingPortTreasuryCredits = 14_000_000;
    public const int PortProductionMaximum = 65_530;
    public const int InitialPortProductivityMinimum = 75;
    public const int InitialPortProductivityRange = 226;
    public const int InitialPortInventoryDays = 5;
    public const int PortCapacityDays = 10;
    public const int PortProductionRatePercentPerDay = 5;
    public const int MaximumPortProductionRegenerationPercentPerVisit = 100;
    public const int PortProductionAddedPerUpgradeUnit = 10;
    public const int FuelOreBaseUnitPrice = 10;
    public const int OrganicsBaseUnitPrice = 20;
    public const int EquipmentBaseUnitPrice = 30;
    public const int ClassicFuelOreBaseUnitPrice = 25;
    public const int ClassicOrganicsBaseUnitPrice = 50;
    public const int ClassicEquipmentBaseUnitPrice = 90;
    public const int MinimumPortUnitPrice = 4;
    public const int MaximumTraderPriceAdjustment = 10;

    public static long GetInitialPortTreasuryCredits(int portClass)
    {
        return portClass switch
        {
            2 or 3 or 4 or 8 => EquipmentBuyingPortTreasuryCredits,
            1 or 5 or 6 or 7 => StandardPortTreasuryCredits,
            _ => 0
        };
    }

    public const int BeaconDensity = 1;
    public const int LimpetMineDensity = 2;
    public const int FighterDensity = 5;
    public const int ArmidMineDensity = 10;
    public const int NavigationHazardDensityPerPercent = 21;
    public const int NavigationHazardDamagePerPercent = 10;
    public const int UnmannedShipDensity = 38;
    public const int MannedShipDensity = 40;
    public const int DestroyedPortDebrisDensity = 50;
    public const int PortDensity = 100;
    public const int FerrengiCapitalShipDensity = 100;
    public const int PlanetDensity = 500;
    public const int CorbomiteBattlePointsPerDevice = 20;
    public const double PlanetShieldDefensiveOdds = 20d;
    public const double PlanetOffensiveFighterOdds = 2d;
    public const double PlanetDefensiveFighterOdds = 3d;

    public static readonly IReadOnlyDictionary<PlanetClass, PlanetProductionProfile> PlanetProductionProfiles =
        new Dictionary<PlanetClass, PlanetProductionProfile>
        {
            [PlanetClass.Earth] = new(
                PlanetClass.Earth, 15_000, 15_000, 15_000, [4, 4, 5, 10, 5, 15],
                30, 70, 130, 100_000, 3, 7, 13, 100_000, 100_000, 1_000_000),
            [PlanetClass.Desert] = new(
                PlanetClass.Desert, 20_000, 20_000, 20_000, [6, 5, 8, 5, 4, 8],
                30, 1_500, 7_500, 200_000, 2, 100, 500, 50_000, 10_000, 1_000_000),
            [PlanetClass.Oceanic] = new(
                PlanetClass.Oceanic, 100_000, 100_000, 100_000, [6, 5, 8, 5, 4, 8],
                300, 30, 1_500, 100_000, 20, 2, 100, 1_000_000, 50_000, 1_000_000),
            [PlanetClass.Mountain] = new(
                PlanetClass.Mountain, 20_000, 20_000, 20_000, [2, 5, 5, 8, 5, 12],
                24, 60, 240, 200_000, 2, 5, 20, 200_000, 200_000, 1_000_000),
            [PlanetClass.Glacial] = new(
                PlanetClass.Glacial, 50_000, 50_000, 50_000, [5, 5, 7, 5, 4, 8],
                1_250, 2_500, 12_500, 20_000, 50, 100, 500, 50_000, 10_000, 1_000_000),
            [PlanetClass.Volcanic] = new(
                PlanetClass.Volcanic, 50_000, null, 50_000, [4, 5, 8, 12, 5, 18],
                50, null, 25_000, 1_000_000, 1, null, 500, 10_000, 100_000, 1_000_000),
            [PlanetClass.VaporousGasGiant] = new(
                PlanetClass.VaporousGasGiant, 1_500, 1_500, 1_500, [8, 4, 5, 5, 4, 8],
                null, null, null, 10_000, null, null, null, 10_000, 10_000, 1_000_000)
        };

    public static readonly IReadOnlyDictionary<int, PortCreationProfile> PortCreationProfiles =
        new Dictionary<int, PortCreationProfile>
        {
            [1] = new(1, "BBS", 25, 12, 6, 39_250),
            [2] = new(2, "BSB", 29, 14, 7, 41_500),
            [3] = new(3, "SBB", 34, 16, 8, 48_000),
            [4] = new(4, "SSB", 20, 10, 5, 37_500),
            [5] = new(5, "SBS", 16, 8, 4, 34_000),
            [6] = new(6, "BSS", 12, 6, 3, 32_500),
            [7] = new(7, "SSS", 7, 4, 2, 30_000),
            [8] = new(8, "BBB", 45, 20, 10, 50_000)
        };

    public static readonly IReadOnlyDictionary<PortProduct, PortUpgradeProfile> PortUpgradeProfiles =
        new Dictionary<PortProduct, PortUpgradeProfile>
        {
            [PortProduct.FuelOre] = new(PortProduct.FuelOre, 1, 250),
            [PortProduct.Organics] = new(PortProduct.Organics, 2, 500),
            [PortProduct.Equipment] = new(PortProduct.Equipment, 3, 900)
        };

    public static readonly IReadOnlyList<HostileSectorEntryStep> HostileSectorEntryOrder =
    [
        HostileSectorEntryStep.LimpetAttach,
        HostileSectorEntryStep.NavigationHazards,
        HostileSectorEntryStep.ArmidMines,
        HostileSectorEntryStep.SectorQCannons,
        HostileSectorEntryStep.FighterEncounter,
        HostileSectorEntryStep.AvoidSectorOffer
    ];

    public static readonly IReadOnlyList<HostilePlanetLandingStep> HostilePlanetLandingOrder =
    [
        HostilePlanetLandingStep.AtmosphericQCannon,
        HostilePlanetLandingStep.PlanetShields,
        HostilePlanetLandingStep.AtmosphericQCannonAfterShieldBreak,
        HostilePlanetLandingStep.OffensiveFighters,
        HostilePlanetLandingStep.DefensiveFighters
    ];

    public static readonly IReadOnlyList<AlienSectorEntryStep> AlienSectorEntryOrder =
    [
        AlienSectorEntryStep.NavigationHazards,
        AlienSectorEntryStep.ArmidMines,
        AlienSectorEntryStep.SectorQCannons,
        AlienSectorEntryStep.FighterEncounter
    ];

    public static readonly IReadOnlyDictionary<RedTradingStrategy, RedTradingEstimate> RedTradingEstimates =
        new Dictionary<RedTradingStrategy, RedTradingEstimate>
        {
            [RedTradingStrategy.SoloSstFurbed] = new(RedTradingStrategy.SoloSstFurbed, 14_035, 0.22d, -15d, 7.33d),
            [RedTradingStrategy.TeamSstFurbed] = new(RedTradingStrategy.TeamSstFurbed, 14_139, 0.113d, -15d, 7.33d),
            [RedTradingStrategy.SoloSdtFurbed] = new(RedTradingStrategy.SoloSdtFurbed, 15_921, 0.31d, -21.18d, 10.35d),
            [RedTradingStrategy.TeamSdtFurbed] = new(RedTradingStrategy.TeamSdtFurbed, 17_271, 0.16d, -21.18d, 10.35d),
            [RedTradingStrategy.MeggaRob] = new(RedTradingStrategy.MeggaRob, 39_728, null, 0d, 0d)
        };

    public static DensityScanResult CalculateDensity(DensityScanInput input)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(input.LimpetMines);
        ArgumentOutOfRangeException.ThrowIfNegative(input.Fighters);
        ArgumentOutOfRangeException.ThrowIfNegative(input.ArmidMines);
        ArgumentOutOfRangeException.ThrowIfNegative(input.NavigationHazardPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(input.NavigationHazardPercent, 100);
        ArgumentOutOfRangeException.ThrowIfNegative(input.UnmannedShips);
        ArgumentOutOfRangeException.ThrowIfNegative(input.MannedShips);
        ArgumentOutOfRangeException.ThrowIfNegative(input.FerrengiCapitalShips);
        ArgumentOutOfRangeException.ThrowIfNegative(input.Planets);
        ArgumentOutOfRangeException.ThrowIfNegative(input.FederationStarshipDensity);

        var density = 0L;
        density += input.HasBeacon ? BeaconDensity : 0;
        density += checked(input.LimpetMines * LimpetMineDensity);
        density += checked(input.Fighters * FighterDensity);
        density += checked(input.ArmidMines * ArmidMineDensity);
        density += input.NavigationHazardPercent * NavigationHazardDensityPerPercent;
        density += input.UnmannedShips * UnmannedShipDensity;
        density += input.MannedShips * MannedShipDensity;
        density += input.HasDestroyedPortDebris ? DestroyedPortDebrisDensity : 0;
        density += input.HasPort ? PortDensity : 0;
        density += input.FerrengiCapitalShips * FerrengiCapitalShipDensity;
        density += input.Planets * PlanetDensity;
        density += input.FederationStarshipDensity;

        return new DensityScanResult(density, input.LimpetMines > 0 || input.HasCloakedShip);
    }

    public static int CalculatePortProductUnitPrice(
        PortProduct product,
        bool portIsSelling,
        int availableQuantity,
        int maximumQuantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(availableQuantity);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumQuantity);

        var utilization = maximumQuantity == 0
            ? 0d
            : Math.Clamp(availableQuantity / (double)maximumQuantity, 0d, 1d);
        var marketFactor = portIsSelling
            ? 1.5d - utilization
            : 1d + utilization;
        var basePrice = product switch
        {
            PortProduct.FuelOre => FuelOreBaseUnitPrice,
            PortProduct.Organics => OrganicsBaseUnitPrice,
            PortProduct.Equipment => EquipmentBaseUnitPrice,
            _ => throw new ArgumentOutOfRangeException(nameof(product), product, "Unknown port product.")
        };

        return Math.Max(
            1,
            (int)Math.Round(basePrice * marketFactor, MidpointRounding.AwayFromZero));
    }

    public static long CalculatePortProductQuote(
        PortProduct product,
        bool portIsSelling,
        int availableQuantity,
        int maximumQuantity,
        int maximumChangePercent,
        long traderExperience,
        int quoteVariance,
        int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(availableQuantity);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumQuantity);
        ArgumentOutOfRangeException.ThrowIfNegative(quantity);

        if (maximumChangePercent == 0)
        {
            return checked((long)CalculatePortProductUnitPrice(
                product,
                portIsSelling,
                availableQuantity,
                maximumQuantity) * quantity);
        }

        var utilization = maximumQuantity == 0
            ? 0d
            : Math.Clamp(availableQuantity / (double)maximumQuantity, 0d, 1d);
        var magnitude = Math.Clamp(Math.Abs(maximumChangePercent), 0, 100);
        var basePrice = product switch
        {
            PortProduct.FuelOre => ClassicFuelOreBaseUnitPrice,
            PortProduct.Organics => ClassicOrganicsBaseUnitPrice,
            PortProduct.Equipment => ClassicEquipmentBaseUnitPrice,
            _ => throw new ArgumentOutOfRangeException(nameof(product), product, "Unknown port product.")
        };
        var marketFactor = portIsSelling
            ? 1d - (utilization * magnitude / 100d)
            : 1d + (utilization * magnitude / 100d);
        var traderAdjustment = Math.Clamp(
            Math.Max(0L, traderExperience) / 100d,
            0d,
            MaximumTraderPriceAdjustment);
        var adjustedUnitPrice = portIsSelling
            ? Math.Max(MinimumPortUnitPrice, (basePrice * marketFactor) - traderAdjustment)
            : (basePrice * marketFactor) + traderAdjustment;
        var signedChange = portIsSelling ? magnitude : -magnitude;
        var quoteFactor = 1d + ((signedChange + Math.Clamp(quoteVariance, -3, 3)) / 1000d);

        return Math.Max(
            1,
            (long)Math.Floor((adjustedUnitPrice * quoteFactor * quantity) + 0.5d));
    }

    public static double CalculatePortTradeHiddenUnitPrice(
        PortProduct product,
        bool portIsSelling,
        int availableQuantity,
        int maximumQuantity,
        int maximumChangePercent,
        long traderExperience,
        int basePriceVariation)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(availableQuantity);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumQuantity);

        var plusMinus = portIsSelling ? -1d : 1d;
        var basePrice = product switch
        {
            PortProduct.FuelOre => 25.5d,
            PortProduct.Organics => 50.5d,
            PortProduct.Equipment => 90.5d,
            _ => throw new ArgumentOutOfRangeException(nameof(product), product, "Unknown port product.")
        };
        var productFactor = product switch
        {
            PortProduct.FuelOre => 0.25d,
            PortProduct.Organics => 0.5d,
            PortProduct.Equipment => 0.9d,
            _ => throw new ArgumentOutOfRangeException(nameof(product), product, "Unknown port product.")
        };
        var experienceAdjustment = traderExperience > 999
            ? 0d
            : plusMinus * ((1000d - Math.Max(0L, traderExperience)) / 100d);
        var productivity = Math.Max(1d, maximumQuantity / 10d);
        var inventoryAdjustment =
            (maximumChangePercent * productFactor * availableQuantity) /
            (10d * productivity);
        var unitPrice =
            (plusMinus * basePriceVariation) + basePrice -
            experienceAdjustment - inventoryAdjustment;

        // The original routine wraps very low prices instead of clamping them.
        while (unitPrice < MinimumPortUnitPrice)
        {
            unitPrice += 1d;
        }

        return unitPrice;
    }

    public static long CalculatePortTradeVisibleQuote(
        double hiddenUnitPrice,
        int quantity,
        int maximumChangePercent,
        int quoteVariance)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hiddenUnitPrice);
        ArgumentOutOfRangeException.ThrowIfNegative(quantity);

        var factor = 1d +
            ((maximumChangePercent + Math.Clamp(quoteVariance, -3, 3)) / 1000d);
        return Math.Max(
            1,
            (long)Math.Floor((hiddenUnitPrice * quantity * factor) + 0.5d));
    }

    public static double AdvancePortTradeHiddenUnitPrice(
        double hiddenUnitPrice,
        long playerOffer,
        int quantity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hiddenUnitPrice);
        ArgumentOutOfRangeException.ThrowIfNegative(playerOffer);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        return (hiddenUnitPrice * 0.7d) + ((playerOffer / (double)quantity) * 0.3d);
    }

    public static long CalculatePortTradeAcceptancePrice(
        double hiddenUnitPrice,
        int quantity,
        int maximumChangePercent,
        int offerRound)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hiddenUnitPrice);
        ArgumentOutOfRangeException.ThrowIfNegative(quantity);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(offerRound);

        var threshold = hiddenUnitPrice * quantity *
            (1d - ((maximumChangePercent / 250d) / offerRound));
        return Math.Max(1, (long)Math.Floor(threshold + 0.5d));
    }

    public static int GetPortMaximumChangePercent(
        PortProduct product,
        bool portIsSelling,
        int randomValue)
    {
        var (minimum, range) = product switch
        {
            PortProduct.FuelOre => (40, 51),
            PortProduct.Organics => (30, 46),
            PortProduct.Equipment => (20, 46),
            _ => throw new ArgumentOutOfRangeException(nameof(product), product, "Unknown port product.")
        };
        var magnitude = minimum + Math.Clamp(randomValue, 0, range - 1);
        return portIsSelling ? magnitude : -magnitude;
    }

    public static int GetPortMaximumChangeRange(PortProduct product)
    {
        return product switch
        {
            PortProduct.FuelOre => 51,
            PortProduct.Organics or PortProduct.Equipment => 46,
            _ => throw new ArgumentOutOfRangeException(nameof(product), product, "Unknown port product.")
        };
    }

    public static DensityScanResult CalculateDensity(Sector sector)
    {
        ArgumentNullException.ThrowIfNull(sector);

        return CalculateDensity(new DensityScanInput(
            HasBeacon: !string.IsNullOrWhiteSpace(sector.Beacon),
            LimpetMines: sector.LimpetMines,
            Fighters: sector.Fighters,
            ArmidMines: sector.ArmidMines,
            NavigationHazardPercent: sector.NavigationHazardPercent,
            UnmannedShips: sector.UnmannedShips,
            MannedShips: sector.MannedShips,
            HasPort: sector.Port is not null,
            Planets: sector.Planets.Count,
            HasCloakedShip: sector.HasCloakedShip,
            HasDestroyedPortDebris: sector.HasDestroyedPortDebris));
    }

    public static long CalculateSectorQCannonDamage(
        long fuelOre,
        double sectorLevelPercent,
        int damageMultiplierPercent = 100)
    {
        ValidateNonNegative(fuelOre, nameof(fuelOre));
        ValidatePercent(sectorLevelPercent, nameof(sectorLevelPercent));
        ArgumentOutOfRangeException.ThrowIfNegative(damageMultiplierPercent);
        return (long)Math.Floor(
            fuelOre * sectorLevelPercent * damageMultiplierPercent / 300d);
    }

    public static long CalculateNavigationHazardDamage(
        int navigationHazardPercent,
        int damagePerPercent = NavigationHazardDamagePerPercent)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(navigationHazardPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(navigationHazardPercent, 100);
        ArgumentOutOfRangeException.ThrowIfNegative(damagePerPercent);
        return checked((long)navigationHazardPercent * damagePerPercent);
    }

    public static bool NavigationHazardCollisionOccurs(int navigationHazardPercent, int roll)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(navigationHazardPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(navigationHazardPercent, 100);
        ArgumentOutOfRangeException.ThrowIfLessThan(roll, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(roll, 100);
        return roll <= navigationHazardPercent;
    }

    public static int CalculateTransWarpLockDecayFailurePercent(
        TimeSpan elapsedSinceLocatorLoss,
        int decayMinutes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(decayMinutes, 0);
        if (elapsedSinceLocatorLoss <= TimeSpan.FromMinutes(1))
        {
            return 0;
        }

        if (decayMinutes == 0)
        {
            return 100;
        }

        return Math.Clamp(
            (int)Math.Round(
                elapsedSinceLocatorLoss.TotalSeconds / (decayMinutes * 60d) * 100d),
            0,
            100);
    }

    public static bool TransWarpLockDecayOccurs(
        TimeSpan elapsedSinceLocatorLoss,
        int decayMinutes,
        int roll)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(roll, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(roll, 100);
        return roll <= CalculateTransWarpLockDecayFailurePercent(
            elapsedSinceLocatorLoss,
            decayMinutes);
    }

    public static long CalculateAtmosphericQCannonDamage(
        long fuelOre,
        double atmosphereLevelPercent,
        int damageMultiplierPercent)
    {
        ValidateNonNegative(fuelOre, nameof(fuelOre));
        ValidatePercent(atmosphereLevelPercent, nameof(atmosphereLevelPercent));
        ArgumentOutOfRangeException.ThrowIfNegative(damageMultiplierPercent);
        return (long)Math.Floor(
            fuelOre * atmosphereLevelPercent * damageMultiplierPercent / 100d);
    }

    public static long EstimateOffensiveFightersSent(long availableOffensiveFighters, long requiredToDestroyShip)
    {
        ValidateNonNegative(availableOffensiveFighters, nameof(availableOffensiveFighters));
        ValidateNonNegative(requiredToDestroyShip, nameof(requiredToDestroyShip));

        var triggerAmount = decimal.Floor(requiredToDestroyShip * 1.25m);
        return (long)Math.Min(availableOffensiveFighters, triggerAmount);
    }

    public static long CalculatePlanetShieldDamage(
        long attackingFighters,
        double attackerOffensiveOdds,
        double planetShieldDefensiveOdds = PlanetShieldDefensiveOdds)
    {
        ValidateNonNegative(attackingFighters, nameof(attackingFighters));
        ValidatePositiveFactor(attackerOffensiveOdds, nameof(attackerOffensiveOdds));
        ValidatePositiveFactor(planetShieldDefensiveOdds, nameof(planetShieldDefensiveOdds));
        if (attackingFighters == 0)
        {
            return 0;
        }

        return Math.Max(
            1,
            (long)Math.Floor(attackingFighters * attackerOffensiveOdds / planetShieldDefensiveOdds));
    }

    public static long CalculatePlanetOffensiveFighterDamage(
        long attackingFighters,
        double defenderDefensiveOdds,
        double planetOffensiveFighterOdds = PlanetOffensiveFighterOdds)
    {
        ValidateNonNegative(attackingFighters, nameof(attackingFighters));
        ValidatePositiveFactor(defenderDefensiveOdds, nameof(defenderDefensiveOdds));
        ValidatePositiveFactor(planetOffensiveFighterOdds, nameof(planetOffensiveFighterOdds));
        if (attackingFighters == 0)
        {
            return 0;
        }

        return Math.Max(
            1,
            (long)Math.Floor(attackingFighters * planetOffensiveFighterOdds / defenderDefensiveOdds));
    }

    public static PlanetFighterCombatResult CalculatePlanetDefensiveFighterCombat(
        long attackingFighters,
        double attackerOffensiveOdds,
        double attackerDefensiveOdds,
        long defendingFighters,
        double planetDefensiveFighterOdds = PlanetDefensiveFighterOdds)
    {
        ValidateNonNegative(attackingFighters, nameof(attackingFighters));
        ValidateNonNegative(defendingFighters, nameof(defendingFighters));
        ValidatePositiveFactor(attackerOffensiveOdds, nameof(attackerOffensiveOdds));
        ValidatePositiveFactor(attackerDefensiveOdds, nameof(attackerDefensiveOdds));
        ValidatePositiveFactor(planetDefensiveFighterOdds, nameof(planetDefensiveFighterOdds));
        if (attackingFighters == 0 || defendingFighters == 0)
        {
            return new PlanetFighterCombatResult(0, 0);
        }

        var defenderLosses = Math.Min(
            defendingFighters,
            Math.Max(
                1,
                (long)Math.Floor(attackingFighters * attackerOffensiveOdds / planetDefensiveFighterOdds)));
        var attackerLosses = Math.Min(
            attackingFighters,
            Math.Max(
                1,
                (long)Math.Ceiling(defendingFighters * planetDefensiveFighterOdds / attackerDefensiveOdds)));
        return new PlanetFighterCombatResult(attackerLosses, defenderLosses);
    }

    public static PlanetFighterCombatResult CalculateOpenTwCasualtyExchange(
        long attackingUnits,
        int attackerOddsWeight,
        long defendingUnits,
        int defenderOddsWeight,
        Func<int, int, int> randomNext)
    {
        ValidateNonNegative(attackingUnits, nameof(attackingUnits));
        ValidateNonNegative(defendingUnits, nameof(defendingUnits));
        ValidateNonNegative(attackerOddsWeight, nameof(attackerOddsWeight));
        ValidateNonNegative(defenderOddsWeight, nameof(defenderOddsWeight));
        ArgumentNullException.ThrowIfNull(randomNext);

        var attackerLosses = 0L;
        var defenderLosses = 0L;
        if (attackingUnits > 0)
        {
            attackerLosses++;
            if (defendingUnits > 0 || attackerLosses < attackingUnits)
            {
                var totalWeight = checked(attackerOddsWeight + defenderOddsWeight);
                do
                {
                    var attackerTakesLoss = totalWeight == 0
                        ? randomNext(1, 101) <= 50
                        : randomNext(1, totalWeight + 1) <= defenderOddsWeight;
                    if (attackerTakesLoss)
                    {
                        attackerLosses++;
                    }
                    else
                    {
                        defenderLosses++;
                    }
                }
                while (attackerLosses < attackingUnits && defenderLosses <= defendingUnits);
            }
        }

        return new PlanetFighterCombatResult(
            Math.Min(attackingUnits, attackerLosses),
            Math.Min(defendingUnits, defenderLosses));
    }

    public static double CalculatePsychicProbeBestPricePercent(
        bool buyingFromPort,
        long agreedPrice,
        double bestPrice)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(agreedPrice);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bestPrice);

        var ratio = buyingFromPort
            ? bestPrice / (double)agreedPrice
            : agreedPrice / (double)bestPrice;
        return ratio * 100d;
    }

    public static int CalculatePortTradeQualityBucket(
        bool buyingFromPort,
        long agreedPrice,
        long bestPrice)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(agreedPrice);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bestPrice);

        var percentage = buyingFromPort
            ? bestPrice * 100m / agreedPrice
            : agreedPrice * 100m / bestPrice;
        return (int)decimal.Floor(Math.Min(percentage, int.MaxValue));
    }

    public static int CalculatePortTradeQualityBucket(
        bool buyingFromPort,
        long agreedPrice,
        double hiddenPrice)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(agreedPrice);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hiddenPrice);

        var rawRatio = buyingFromPort
            ? Math.Truncate((hiddenPrice * 10_000d) / agreedPrice)
            : Math.Truncate((agreedPrice * 10_000d) / hiddenPrice);
        return (int)Math.Min(rawRatio / 100d, int.MaxValue);
    }

    public static bool WillTraderFlee(
        long attackerFighters,
        long defenderFighters,
        long defenderShields,
        int thresholdPercent = 125)
    {
        ValidateNonNegative(attackerFighters, nameof(attackerFighters));
        ValidateNonNegative(defenderFighters, nameof(defenderFighters));
        ValidateNonNegative(defenderShields, nameof(defenderShields));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(thresholdPercent);

        return attackerFighters >
            (defenderFighters + defenderShields) * thresholdPercent / 100d;
    }

    public static PlanetFighterCombatResult CalculateSectorFighterCombat(
        long attackingFighters,
        double attackerOffensiveOdds,
        long defendingFighters,
        Func<int, int, int> randomNext)
    {
        ValidatePositiveFactor(attackerOffensiveOdds, nameof(attackerOffensiveOdds));
        // Deployed fighters use the standard grid defense weight.
        return CalculateOpenTwCasualtyExchange(
            attackingFighters,
            Math.Max(1, checked((int)Math.Round(attackerOffensiveOdds * 10d))),
            defendingFighters,
            10,
            randomNext);
    }

    public static ShipCombatDamage CalculateShipCombatDamage(
        long attackingFighters,
        double attackerOffensiveOdds,
        double defenderDefensiveOdds,
        long defenderShields,
        long defenderFighters,
        Func<int, int, int> randomNext,
        bool unmannedDefender = false)
    {
        ValidateNonNegative(attackingFighters, nameof(attackingFighters));
        ValidateNonNegative(defenderShields, nameof(defenderShields));
        ValidateNonNegative(defenderFighters, nameof(defenderFighters));
        ValidatePositiveFactor(attackerOffensiveOdds, nameof(attackerOffensiveOdds));
        ValidatePositiveFactor(defenderDefensiveOdds, nameof(defenderDefensiveOdds));

        if (attackingFighters == 0)
        {
            return new ShipCombatDamage(0, 0, 0);
        }

        // Unmanned ships defend at half strength; surviving attack fighters return.
        var exchange = CalculateOpenTwCasualtyExchange(
            attackingFighters,
            Math.Max(1, checked((int)Math.Round(attackerOffensiveOdds * 100d))),
            checked(defenderShields + defenderFighters),
            Math.Max(1, checked((int)Math.Round(defenderDefensiveOdds * (unmannedDefender ? 50d : 100d)))),
            randomNext);
        return CalculateBattlePointDamage(exchange.DefenderLosses, defenderShields, defenderFighters) with
        {
            AttackerLosses = exchange.AttackerLosses
        };
    }

    public static ShipCombatDamage CalculateBattlePointDamage(
        long battlePoints,
        long defenderShields,
        long defenderFighters)
    {
        ValidateNonNegative(battlePoints, nameof(battlePoints));
        ValidateNonNegative(defenderShields, nameof(defenderShields));
        ValidateNonNegative(defenderFighters, nameof(defenderFighters));

        var shieldDamage = Math.Min(defenderShields, battlePoints);
        var fighterDamage = Math.Min(defenderFighters, battlePoints - shieldDamage);
        return new ShipCombatDamage(battlePoints, shieldDamage, fighterDamage);
    }

    public static long CalculateCorbomiteBattlePoints(long devices)
    {
        ValidateNonNegative(devices, nameof(devices));
        return checked(devices * CorbomiteBattlePointsPerDevice);
    }

    public static long EstimatePortDestructionFighters(long portDefensiveValue, double shipOdds)
    {
        ValidateNonNegative(portDefensiveValue, nameof(portDefensiveValue));
        if (shipOdds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(shipOdds), shipOdds, "Ship odds must be greater than zero.");
        }

        return (long)Math.Ceiling(portDefensiveValue * (22d / shipOdds));
    }

    public static PortCombatDefense CalculatePortCombatDefense(PortInfo port, int specialPortLevel = 1)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentOutOfRangeException.ThrowIfNegative(port.DefensiveValue);
        var special = port.Class is 0 or 9;
        specialPortLevel = Math.Clamp(specialPortLevel, 1, 65_000);
        long basePoints;
        if (special)
        {
            basePoints = specialPortLevel * 25_000L;
        }
        else
        {
            long resources = 0;
            var maxima = new[] { port.FuelOreMaximum, port.OrganicsMaximum, port.EquipmentMaximum };
            var quantities = new[] { port.FuelOre, port.Organics, port.Equipment };
            for (var index = 0; index < 3; index++)
            {
                var selling = index < port.ProductPattern.Length && port.ProductPattern[index] == 'S';
                var stock = selling ? quantities[index] : maxima[index] - quantities[index];
                resources += 2L * maxima[index] + stock;
            }
            basePoints = resources / 20;
        }

        var firepower = port.DefensiveValue;
        var points = checked((long)Math.Round(basePoints * (firepower / 100m), MidpointRounding.ToEven));
        var baseOdds = special ? Math.Min(95, 74 + specialPortLevel) : 20;
        var oddsAdjustment = firepower >= 100
            ? (int)Math.Round(firepower / 100m, MidpointRounding.ToEven)
            : firepower == 0 ? 0 : -(int)Math.Round(100m / firepower, MidpointRounding.ToEven);
        return new PortCombatDefense(points, Math.Clamp(baseOdds + oddsAdjustment, 0, 95));
    }

    public static PortCombatWaveResult CalculatePortCombatWave(
        long attackingFighters,
        long remainingDefensePoints,
        double shipOffensiveOdds,
        double portDefensiveOdds,
        Func<int, int, int> randomNext)
    {
        ValidateNonNegative(attackingFighters, nameof(attackingFighters));
        ValidateNonNegative(remainingDefensePoints, nameof(remainingDefensePoints));
        ValidatePositiveFactor(shipOffensiveOdds, nameof(shipOffensiveOdds));
        if (!double.IsFinite(portDefensiveOdds) || portDefensiveOdds < 0)
            throw new ArgumentOutOfRangeException(nameof(portDefensiveOdds));
        ArgumentNullException.ThrowIfNull(randomNext);

        if (attackingFighters == 0)
        {
            return new PortCombatWaveResult(0, 0, false);
        }

        // OpenTW stores combat odds in twentieths and always consumes the first
        // fighter before resolving the remaining fighter-by-fighter contest.
        var shipWeight = Math.Max(1, (int)Math.Round(shipOffensiveOdds * 20d));
        var portWeight = Math.Max(0, (int)Math.Round(portDefensiveOdds * 20d));
        var totalWeight = checked(shipWeight + portWeight);
        long fightersLost = 1;
        long defenseDamage = 0;
        if (remainingDefensePoints > 0 || fightersLost < attackingFighters)
        {
            do
            {
                if (randomNext(1, totalWeight + 1) <= portWeight)
                    fightersLost++;
                else
                    defenseDamage++;
            }
            while (fightersLost < attackingFighters && defenseDamage <= remainingDefensePoints);
        }

        var destroyed = defenseDamage > remainingDefensePoints;
        if (destroyed)
        {
            defenseDamage = remainingDefensePoints;
        }

        return new PortCombatWaveResult(Math.Min(attackingFighters, fightersLost), defenseDamage, destroyed);
    }

    public static AlignmentExperienceDelta CalculateTraderCombatDelta(
        long yourFightersLost,
        long enemyAlignment,
        AlignmentRelationship relationship)
    {
        ValidateNonNegative(yourFightersLost, nameof(yourFightersLost));

        var experienceDivisor = relationship switch
        {
            AlignmentRelationship.OppositeColor => 15d,
            AlignmentRelationship.SameColor => 35d,
            AlignmentRelationship.Neutral => 25d,
            _ => throw new ArgumentOutOfRangeException(nameof(relationship), relationship, "Unknown alignment relationship.")
        };

        var alignment = -((yourFightersLost / 1000d) * (enemyAlignment * 0.2d));
        var experience = yourFightersLost / experienceDivisor;
        return new AlignmentExperienceDelta(alignment, experience);
    }

    public static AlignmentExperienceDelta CalculateTraderDefeatReward(
        long enemyExperience,
        long enemyAlignment)
    {
        ValidateNonNegative(enemyExperience, nameof(enemyExperience));

        return new AlignmentExperienceDelta(
            Alignment: enemyAlignment * -0.5d,
            Experience: enemyExperience * 0.1d);
    }

    public static bool AlienAggressionIsLimitedByAlignment(
        long targetAlignment,
        long alienAlignment)
    {
        return alienAlignment >= 0
            ? targetAlignment >= alienAlignment
            : targetAlignment <= alienAlignment;
    }

    public static bool AlienRaceIsIgnored(
        long actingRaceAlignment,
        long targetRaceAlignment,
        bool ignoresOtherAlienRaces,
        bool ignoresRacesByAlignment)
    {
        if (!ignoresOtherAlienRaces)
        {
            return false;
        }

        if (!ignoresRacesByAlignment)
        {
            return true;
        }

        return (actingRaceAlignment < 0) == (targetRaceAlignment < 0);
    }

    public static long CalculateAlienKillBounty(int gameAgeDays, int alienOrdinal)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(gameAgeDays);
        ArgumentOutOfRangeException.ThrowIfNegative(alienOrdinal);

        return checked(
            (long)Math.Min(100, alienOrdinal + 1) *
            2_500L *
            (gameAgeDays / 40));
    }

    public static AlignmentExperienceDelta CalculateShipDestroyedPenalty(
        long experience,
        long alignment)
    {
        ValidateNonNegative(experience, nameof(experience));

        return new AlignmentExperienceDelta(
            Alignment: alignment * -0.5d,
            Experience: experience * -0.5d);
    }

    public static (long Fighters, long Shields) CalculateEscapePodLoadout(long maximumFighters, long maximumShields)
    {
        ValidateNonNegative(maximumFighters, nameof(maximumFighters));
        ValidateNonNegative(maximumShields, nameof(maximumShields));
        // Round midpoint values to even rather than truncating.
        return (
            (long)decimal.Round(maximumFighters / 50m, 0, MidpointRounding.ToEven),
            (long)decimal.Round(maximumShields * 3m / 5m, 0, MidpointRounding.ToEven));
    }

    public static AlignmentExperienceDelta CalculateEscapePodDestroyedPenalty(long experience)
    {
        ValidateNonNegative(experience, nameof(experience));

        return new AlignmentExperienceDelta(
            Alignment: 0d,
            Experience: experience * -0.1d);
    }

    public static AlignmentExperienceDelta CalculatePlanetKillDelta(long enemyExperience, long enemyAlignment)
    {
        ValidateNonNegative(enemyExperience, nameof(enemyExperience));

        return new AlignmentExperienceDelta(
            Alignment: enemyAlignment * -0.3333d - 1d,
            Experience: enemyExperience * 0.1666d + 50d);
    }

    public static AlignmentExperienceDelta CalculatePortKillDelta(long enemyExperience, long enemyAlignment)
    {
        ValidateNonNegative(enemyExperience, nameof(enemyExperience));

        return new AlignmentExperienceDelta(
            Alignment: enemyAlignment * -1d - 55d,
            Experience: enemyExperience * 0.1666d + 50d);
    }

    public static AlignmentExperienceDelta CalculatePortStealDelta(long holds)
    {
        ValidateNonNegative(holds, nameof(holds));

        return new AlignmentExperienceDelta(
            Alignment: -Math.Floor(holds * 0.18d),
            Experience: Math.Floor(holds * 0.09d));
    }

    public static AlignmentExperienceDelta CalculatePortRobDelta(long credits)
    {
        ValidateNonNegative(credits, nameof(credits));

        return new AlignmentExperienceDelta(
            Alignment: -Math.Floor(credits / 1_000d),
            Experience: Math.Floor(credits / 2_000d));
    }

    public static AlignmentExperienceDelta CalculatePlanetCreationDelta(long currentAlignment)
    {
        var action = currentAlignment switch
        {
            > 0 => GameplayAction.GoodCreatesPlanet,
            < 0 => GameplayAction.EvilCreatesPlanet,
            _ => GameplayAction.NeutralCreatesPlanet
        };

        return CalculateCommonActionDelta(action);
    }

    public static AlignmentExperienceDelta CalculateCommonActionDelta(GameplayAction action, long amount = 1)
    {
        ValidateNonNegative(amount, nameof(amount));

        return action switch
        {
            GameplayAction.FirstDailyLogin => new AlignmentExperienceDelta(1d, 1d),
            GameplayAction.DestroyPort => new AlignmentExperienceDelta(-50d, 50d),
            GameplayAction.DestroyPlanet => new AlignmentExperienceDelta(-1d, 50d),
            GameplayAction.GoodCreatesPlanet => new AlignmentExperienceDelta(10d, 25d),
            GameplayAction.NeutralCreatesPlanet => new AlignmentExperienceDelta(0d, 25d),
            GameplayAction.EvilCreatesPlanet => new AlignmentExperienceDelta(-10d, 25d),
            GameplayAction.GoodJettisonsColonist => new AlignmentExperienceDelta(-1d * amount, 0d),
            GameplayAction.BreakIntoAnotherCorp => new AlignmentExperienceDelta(-1d, 0d),
            GameplayAction.RewardOnEvilTrader => new AlignmentExperienceDelta(Math.Floor(amount / 1_000d), 0d),
            GameplayAction.BountyOnGoodTrader => new AlignmentExperienceDelta(-Math.Floor(amount / 250d), 0d),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown gameplay action.")
        };
    }

    public static long CalculateMixedCorpExternExperienceLoss(long outlierAlignment)
    {
        // Divide before negating so long.MinValue remains representable.
        return outlierAlignment < 0
            ? -(outlierAlignment / 4)
            : outlierAlignment / 4;
    }

    public static long CalculateTotalHoldCost(long baseHoldCost, int targetHolds)
    {
        ValidateNonNegative(baseHoldCost, nameof(baseHoldCost));
        ArgumentOutOfRangeException.ThrowIfNegative(targetHolds);

        return checked((baseHoldCost * targetHolds) + (((20L * targetHolds) * (targetHolds - 1)) / 2));
    }

    public static long CalculateHoldUpgradeCost(long baseHoldCost, int currentHolds, int targetHolds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(currentHolds);
        ArgumentOutOfRangeException.ThrowIfLessThan(targetHolds, currentHolds);

        return CalculateTotalHoldCost(baseHoldCost, targetHolds) - CalculateTotalHoldCost(baseHoldCost, currentHolds);
    }

    public static long CalculateBaseHoldCost(long actualNextHoldCost, int currentHolds)
    {
        ValidateNonNegative(actualNextHoldCost, nameof(actualNextHoldCost));
        ArgumentOutOfRangeException.ThrowIfNegative(currentHolds);

        return actualNextHoldCost - (currentHolds * 20L);
    }

    public static long CalculateDisplayedNextHoldCost(long baseHoldCost, int currentHolds)
    {
        ValidateNonNegative(baseHoldCost, nameof(baseHoldCost));
        ArgumentOutOfRangeException.ThrowIfNegative(currentHolds);

        var actualNextHoldCost = checked(baseHoldCost + (currentHolds * 20L));
        return Math.Max(0, actualNextHoldCost - 1);
    }

    public static (int FighterUnitPrice, int ShieldUnitPrice) CalculateClassZeroUnitPrices(
        DateTimeOffset localNow)
    {
        var epoch = new DateTimeOffset(2000, 1, 1, 0, 0, 0, localNow.Offset);
        var clockHours = (localNow - epoch).TotalHours;
        var fighterPrice =
            ((Math.Sin((clockHours / 300d * 0.89714d) + (Math.PI / 2d)) * 20d) + 100d) * 2d;
        return (
            (int)Math.Truncate(fighterPrice),
            (int)Math.Truncate(350d - fighterPrice));
    }

    public static int CalculateClassNinePriceSeed(int universeSeed, long sectorId)
    {
        if (sectorId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sectorId));
        }

        // Multiplication by an odd 32-bit value is bijective, so sector ids receive
        // distinct seeds within a universe even when the arithmetic wraps.
        return unchecked(universeSeed + (int)(sectorId * 0x9E3779B9L));
    }

    public static (int FighterUnitPrice, int ShieldUnitPrice) CalculateClassNineUnitPrices(
        DateTimeOffset localNow,
        int priceSeed)
    {
        var localDate = DateOnly.FromDateTime(localNow.DateTime);
        var dayNumber = localDate.DayNumber;
        var value = unchecked((uint)priceSeed + ((uint)dayNumber * 0x85EBCA6BU));
        value ^= value >> 16;
        value = unchecked(value * 0x7FEB352DU);
        value ^= value >> 15;
        value = unchecked(value * 0x846CA68BU);
        value ^= value >> 16;
        var fighterPrice = 160 + (int)(value % 81U);
        return (fighterPrice, 350 - fighterPrice);
    }

    public static int CalculateMaximumAffordableHoldUpgrade(
        long baseHoldCost,
        int currentHolds,
        int maximumAdditionalHolds,
        long availableCredits)
    {
        ValidateNonNegative(baseHoldCost, nameof(baseHoldCost));
        ArgumentOutOfRangeException.ThrowIfNegative(currentHolds);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumAdditionalHolds);
        ValidateNonNegative(availableCredits, nameof(availableCredits));

        var low = 0;
        var high = maximumAdditionalHolds;
        while (low < high)
        {
            var candidate = low + ((high - low + 1) / 2);
            var targetHolds = checked(currentHolds + candidate);
            var cost = CalculateHoldUpgradeCost(baseHoldCost, currentHolds, targetHolds);
            if (cost <= availableCredits)
            {
                low = candidate;
            }
            else
            {
                high = candidate - 1;
            }
        }

        return low;
    }

    public static long EstimateRobLimitCredits(long experience, double robFactor)
    {
        ValidateNonNegative(experience, nameof(experience));
        ValidatePositiveFactor(robFactor, nameof(robFactor));

        return (long)Math.Floor((100d / (30d * robFactor)) * experience);
    }

    public static long CalculateAlienDesiredCashReserve(
        long fighters,
        long shields,
        double defensiveOdds)
    {
        ValidateNonNegative(fighters, nameof(fighters));
        ValidateNonNegative(shields, nameof(shields));
        ValidatePositiveFactor(defensiveOdds, nameof(defensiveOdds));

        var defensiveValue = Math.Max(
            100d,
            (fighters + shields) * defensiveOdds * 1.1d);
        var roundedDefensiveValue = Math.Round(
            defensiveValue,
            MidpointRounding.ToEven);
        var classicUnitCost = (100d + (20d / Math.Sqrt(2d))) * 2d;
        return Math.Max(
            1L,
            (long)Math.Floor(roundedDefensiveValue * classicUnitCost));
    }

    public static double CalculatePortRobBustChancePercent(
        long credits,
        long experience,
        int robFactorPercent,
        bool mbbsCompatibility,
        bool allowMbbsMegaRobBug)
    {
        ValidateNonNegative(credits, nameof(credits));
        ValidateNonNegative(experience, nameof(experience));
        if (robFactorPercent is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(robFactorPercent),
                robFactorPercent,
                "Rob factor percentage must be between 1 and 100.");
        }

        if (mbbsCompatibility &&
            allowMbbsMegaRobBug &&
            credits > 3_276_799 &&
            credits < 6_553_599)
        {
            return 2d;
        }

        var rawRobFactor = robFactorPercent * 30d / 100d;
        return Math.Max(2d, credits / 100d - experience / rawRobFactor);
    }

    public static long CalculateAlienPortRobProfitCap(
        long portProfitCredits,
        int maximumProfitPercent)
    {
        ValidateNonNegative(portProfitCredits, nameof(portProfitCredits));
        if (maximumProfitPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumProfitPercent),
                maximumProfitPercent,
                "Maximum profit percent must be between 0 and 100.");
        }

        return checked(portProfitCredits * maximumProfitPercent / 100);
    }

    public static int EstimateStealLimitHolds(long experience, double stealFactor)
    {
        ValidateNonNegative(experience, nameof(experience));
        ValidatePositiveFactor(stealFactor, nameof(stealFactor));

        return (int)Math.Floor(experience / (30d * stealFactor));
    }

    public static long CalculatePlanetEffectivePopulation(long colonists, int optimalColonists)
    {
        ValidateNonNegative(colonists, nameof(colonists));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(optimalColonists);

        var maximumColonists = checked(optimalColonists * 2L);
        return Math.Max(0L, Math.Min(colonists, maximumColonists - colonists));
    }

    public static long CalculatePlanetDailyProduct(
        long colonists,
        int optimalColonists,
        int? productionRatio,
        int productionLevelPercent = 100)
    {
        ValidateProductionLevel(productionLevelPercent);
        if (productionRatio is null)
        {
            return 0;
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(productionRatio.Value);
        var effectivePopulation = CalculatePlanetEffectivePopulation(colonists, optimalColonists);
        var allocatedPopulation = effectivePopulation * productionLevelPercent / 100L;
        return allocatedPopulation / productionRatio.Value;
    }

    public static PlanetDailyProduction CalculatePlanetDailyProduction(
        PlanetProductionProfile profile,
        long fuelOreColonists,
        long organicsColonists,
        long equipmentColonists,
        int fuelOreProductionLevelPercent = 100,
        int organicsProductionLevelPercent = 100,
        int equipmentProductionLevelPercent = 100)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateNonNegative(fuelOreColonists, nameof(fuelOreColonists));
        ValidateNonNegative(organicsColonists, nameof(organicsColonists));
        ValidateNonNegative(equipmentColonists, nameof(equipmentColonists));
        ValidateProductionLevel(fuelOreProductionLevelPercent);
        ValidateProductionLevel(organicsProductionLevelPercent);
        ValidateProductionLevel(equipmentProductionLevelPercent);

        var effectiveFuelOrePopulation = ScalePlanetEffectivePopulation(
            fuelOreColonists,
            profile.OptimalFuelOreColonists,
            fuelOreProductionLevelPercent);
        var effectiveOrganicsPopulation = profile.OptimalOrganicsColonists is { } optimalOrganics
            ? ScalePlanetEffectivePopulation(
                organicsColonists,
                optimalOrganics,
                organicsProductionLevelPercent)
            : 0;
        var effectiveEquipmentPopulation = ScalePlanetEffectivePopulation(
            equipmentColonists,
            profile.OptimalEquipmentColonists,
            equipmentProductionLevelPercent);

        var fuelOre = DividePlanetProduction(
            effectiveFuelOrePopulation,
            profile.FuelOreProductionRatio);
        var organics = DividePlanetProduction(
            effectiveOrganicsPopulation,
            profile.OrganicsProductionRatio);
        var equipment = DividePlanetProduction(
            effectiveEquipmentPopulation,
            profile.EquipmentProductionRatio);
        var fighters =
            DividePlanetProduction(effectiveFuelOrePopulation, profile.FuelOreFighterFactor) +
            DividePlanetProduction(effectiveOrganicsPopulation, profile.OrganicsFighterFactor) +
            DividePlanetProduction(effectiveEquipmentPopulation, profile.EquipmentFighterFactor);
        var totalColonists = fuelOreColonists + organicsColonists + equipmentColonists;
        var fighterColonistsPerUnit = fighters <= 0 ? 0 : totalColonists / fighters;

        return new PlanetDailyProduction(
            fuelOre,
            organics,
            equipment,
            fighters,
            fighterColonistsPerUnit);
    }

    public static int? GetFighterFactor(PlanetProductionProfile profile, PlanetProductionType type)
    {
        ArgumentNullException.ThrowIfNull(profile);

        return type switch
        {
            PlanetProductionType.FuelOre => profile.FuelOreFighterFactor,
            PlanetProductionType.Organics => profile.OrganicsFighterFactor,
            PlanetProductionType.Equipment => profile.EquipmentFighterFactor,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown production type.")
        };
    }

    private static long ScalePlanetEffectivePopulation(
        long colonists,
        int optimalColonists,
        int productionLevelPercent)
    {
        return CalculatePlanetEffectivePopulation(colonists, optimalColonists) *
            productionLevelPercent /
            100L;
    }

    private static long DividePlanetProduction(long effectivePopulation, int? factor)
    {
        return factor is null ? 0 : effectivePopulation / factor.Value;
    }

    private static void ValidateProductionLevel(int productionLevelPercent)
    {
        if (productionLevelPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(productionLevelPercent),
                productionLevelPercent,
                "Production level must be between 0 and 100 percent.");
        }
    }

    private static void ValidateNonNegative(long value, string parameterName)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Value must be zero or greater.");
        }
    }

    private static void ValidatePercent(double value, string parameterName)
    {
        if (value is < 0d or > 1d)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Use decimal percentages between 0 and 1.");
        }
    }

    private static void ValidatePositiveFactor(double value, string parameterName)
    {
        if (value <= 0d)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Factor must be greater than zero.");
        }
    }
}

public sealed record PortCombatWaveResult(
    long FightersLost,
    long DefenseDamage,
    bool PortDestroyed);
