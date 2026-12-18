namespace OpenTW.Core;

public sealed record PlanetClassDefinition(
    string Key,
    int CategoryNumber,
    PlanetClass BaseClass,
    string ClassCode,
    string Name,
    string Description,
    int MaximumFuelOre,
    int MaximumOrganics,
    int MaximumEquipment,
    int MaximumFuelOreColonists,
    int MaximumOrganicsColonists,
    int MaximumEquipmentColonists,
    int? FuelOreProductionRatio,
    int? OrganicsProductionRatio,
    int? EquipmentProductionRatio,
    int FighterProductionRatio,
    IReadOnlyList<int> CitadelUpgradeDays,
    long MaximumFighters,
    long MaximumShields,
    bool General = true,
    string Maker = "",
    IReadOnlyList<int>? CitadelUpgradeColonists = null,
    IReadOnlyList<int>? CitadelUpgradeFuelOre = null,
    IReadOnlyList<int>? CitadelUpgradeOrganics = null,
    IReadOnlyList<int>? CitadelUpgradeEquipment = null,
    string NameMarkup = "",
    int StartingFuelOre = 0,
    int StartingOrganics = 0,
    int StartingEquipment = 0,
    int HazardLevel = 1,
    int HabitabilityRating = 100,
    string AnsiAssetName = "",
    string TextAssetName = "",
    bool RestrictedStartingProducts = false,
    bool AtomicDetonatorResistant = false,
    int CatalogPage = 1)
{
    public const string CatalogKeys = "ABCDEFGHIJKLMNOPR";
    public const decimal DefaultTreasuryDailyInterestPercent = 2m;

    public decimal TreasuryDailyInterestPercent { get; init; } = DefaultTreasuryDailyInterestPercent;

    public string DisplayName => $"Class {ClassCode}, {Name}";

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Key) ||
            Key.Length != 1 ||
            !CatalogKeys.Contains(Key, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Planet catalog keys must be A through P or R.",
                nameof(Key));
        }
        if (CategoryNumber < 0)
            throw new ArgumentOutOfRangeException(nameof(CategoryNumber));
        if (CatalogPage < 1)
            throw new ArgumentOutOfRangeException(nameof(CatalogPage));
        if (!Enum.IsDefined(BaseClass))
            throw new ArgumentOutOfRangeException(nameof(BaseClass));
        if (string.IsNullOrWhiteSpace(ClassCode) || string.IsNullOrWhiteSpace(Name))
            throw new ArgumentException("Planet class code and name cannot be empty.");
        if (MaximumFuelOre < 0 || MaximumOrganics < 0 || MaximumEquipment < 0 ||
            MaximumFuelOreColonists < 0 || MaximumOrganicsColonists < 0 ||
            MaximumEquipmentColonists < 0 || MaximumFighters < 0 || MaximumShields < 0 ||
            StartingFuelOre < 0 || StartingOrganics < 0 || StartingEquipment < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumFuelOre), "Planet maxima cannot be negative.");
        }
        if (HazardLevel is < byte.MinValue or > byte.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(HazardLevel));
        if (HabitabilityRating is < byte.MinValue or > byte.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(HabitabilityRating));
        ArgumentNullException.ThrowIfNull(AnsiAssetName);
        ArgumentNullException.ThrowIfNull(TextAssetName);
        if (AnsiAssetName.Length > 8 || TextAssetName.Length > 8)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AnsiAssetName),
                "OpenTW planet asset stems are limited to 8 characters.");
        }

        ValidateRatio(FuelOreProductionRatio, nameof(FuelOreProductionRatio));
        ValidateRatio(OrganicsProductionRatio, nameof(OrganicsProductionRatio));
        ValidateRatio(EquipmentProductionRatio, nameof(EquipmentProductionRatio));
        if (FighterProductionRatio < 0)
            throw new ArgumentOutOfRangeException(nameof(FighterProductionRatio));
        if (TreasuryDailyInterestPercent is < -10m or > 100m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TreasuryDailyInterestPercent),
                "Daily treasury interest must be between -10% and 100%.");
        }
        if (CitadelUpgradeDays is null || CitadelUpgradeDays.Count != 6 ||
            CitadelUpgradeDays.Any(days => days < 0))
        {
            throw new ArgumentException("Planet classes require six non-negative citadel build times.");
        }

        var citadelRequirementLists = new object?[]
        {
            CitadelUpgradeColonists,
            CitadelUpgradeFuelOre,
            CitadelUpgradeOrganics,
            CitadelUpgradeEquipment
        };
        if (citadelRequirementLists.Any(value => value is not null) &&
            citadelRequirementLists.Any(value => value is null))
        {
            throw new ArgumentException("Citadel requirements must define all four resource lists or none of them.");
        }
        if (CitadelUpgradeColonists is not null &&
            (CitadelUpgradeColonists.Count != 6 || CitadelUpgradeColonists.Any(value => value < 0) ||
             CitadelUpgradeFuelOre!.Count != 6 || CitadelUpgradeFuelOre.Any(value => value < 0) ||
             CitadelUpgradeOrganics!.Count != 6 || CitadelUpgradeOrganics.Any(value => value < 0) ||
             CitadelUpgradeEquipment!.Count != 6 || CitadelUpgradeEquipment.Any(value => value < 0)))
        {
            throw new ArgumentException("Planet classes require six non-negative values for each citadel requirement.");
        }
    }

    public static void ValidateCatalog(IReadOnlyList<PlanetClassDefinition> definitions)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        if (definitions.Count < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(definitions),
                "Planet catalogs must contain at least one record.");
        }

        var pageKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var categories = new HashSet<int>();
        foreach (PlanetClassDefinition definition in definitions)
        {
            ArgumentNullException.ThrowIfNull(definition);
            definition.Validate();
            var pageKey = $"{definition.CatalogPage}:{definition.Key}";
            if (!pageKeys.Add(pageKey) || !categories.Add(definition.CategoryNumber))
            {
                throw new ArgumentException(
                    $"Planet class '{definition.Name}' has a duplicate catalog page/key or category.",
                    nameof(definitions));
            }
        }

        if (!definitions.Any(definition => definition.General))
        {
            throw new ArgumentException(
                "A custom planet catalog must contain at least one general Genesis class.",
                nameof(definitions));
        }
    }

    public PlanetProductionProfile ToProductionProfile()
    {
        Validate();
        var fuelOreProductionRatio = RuntimeProductionRatio(FuelOreProductionRatio);
        var organicsProductionRatio = RuntimeProductionRatio(OrganicsProductionRatio);
        var equipmentProductionRatio = RuntimeProductionRatio(EquipmentProductionRatio);
        return new PlanetProductionProfile(
            BaseClass,
            Math.Max(1, MaximumFuelOreColonists / 2),
            organicsProductionRatio is null
                ? null
                : Math.Max(1, MaximumOrganicsColonists / 2),
            Math.Max(1, MaximumEquipmentColonists / 2),
            CitadelUpgradeDays,
            FighterFactor(fuelOreProductionRatio),
            FighterFactor(organicsProductionRatio),
            FighterFactor(equipmentProductionRatio),
            MaximumFuelOre,
            fuelOreProductionRatio,
            organicsProductionRatio,
            equipmentProductionRatio,
            MaximumOrganics,
            MaximumEquipment,
            MaximumFighters);
    }

    internal static PlanetClassDefinition FromStock(PlanetSpecCatalogEntry entry)
    {
        var profile = OpenTwFormulas.PlanetProductionProfiles[entry.PlanetClass];
        var fighterRatio = ResolveStockFighterRatio(profile);
        return new PlanetClassDefinition(
            entry.Key,
            entry.Category,
            entry.PlanetClass,
            entry.ClassCode,
            entry.Name,
            entry.Description,
            profile.MaximumFuelOre,
            profile.MaximumOrganics,
            profile.MaximumEquipment,
            checked(profile.OptimalFuelOreColonists * 2),
            checked((profile.OptimalOrganicsColonists ?? 0) * 2),
            checked(profile.OptimalEquipmentColonists * 2),
            profile.FuelOreProductionRatio,
            profile.OrganicsProductionRatio,
            profile.EquipmentProductionRatio,
            fighterRatio,
            profile.CitadelUpgradeDays,
            profile.MaximumFighters,
            MaximumShields: 50_000,
            HazardLevel: GetStockHazardLevel(entry.PlanetClass),
            HabitabilityRating: GetStockHabitabilityRating(entry.PlanetClass));
    }

    private int? FighterFactor(int? productionRatio)
    {
        return productionRatio is null || FighterProductionRatio is 0 or 9999
            ? null
            : checked(productionRatio.Value * FighterProductionRatio);
    }

    private static int? RuntimeProductionRatio(int? productionRatio) =>
        productionRatio is null or 9999 ? null : productionRatio;

    private static int ResolveStockFighterRatio(PlanetProductionProfile profile)
    {
        var candidates = new[]
        {
            DivideFactor(profile.FuelOreFighterFactor, profile.FuelOreProductionRatio),
            DivideFactor(profile.OrganicsFighterFactor, profile.OrganicsProductionRatio),
            DivideFactor(profile.EquipmentFighterFactor, profile.EquipmentProductionRatio)
        };
        return candidates.FirstOrDefault(value => value > 0);
    }

    private static int GetStockHazardLevel(PlanetClass planetClass) => planetClass switch
    {
        PlanetClass.Earth => 1,
        PlanetClass.Desert => 2,
        PlanetClass.Oceanic => 2,
        PlanetClass.Mountain => 3,
        PlanetClass.Glacial => 5,
        PlanetClass.Volcanic => 7,
        PlanetClass.VaporousGasGiant => 8,
        _ => 1
    };

    private static int GetStockHabitabilityRating(PlanetClass planetClass) => planetClass switch
    {
        PlanetClass.Earth => 100,
        PlanetClass.Desert => 98,
        PlanetClass.Oceanic => 98,
        PlanetClass.Mountain => 98,
        PlanetClass.Glacial => 92,
        PlanetClass.Volcanic => 90,
        PlanetClass.VaporousGasGiant => 88,
        _ => 100
    };

    private static int DivideFactor(int? fighterFactor, int? productionRatio)
    {
        return fighterFactor is null || productionRatio is null || productionRatio == 0
            ? 0
            : fighterFactor.Value / productionRatio.Value;
    }

    private static void ValidateRatio(int? ratio, string name)
    {
        if (ratio is <= 0)
            throw new ArgumentOutOfRangeException(name, "Production ratios must be positive when present.");
    }
}
