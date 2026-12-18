using System.Text.Json.Serialization;

namespace OpenTW.Core;

public enum AlienFormulaMode
{
    // Linear 1: r((r(A)+C)*(T+B))
    Experience = 0,
    // Linear 2: r(A*(T+B))+C
    AgeScaled = 1,
    // Linear 3: A*(r(T)+B)+C
    Holds = 2,
    // Linear 4: r(1/A*(X+B)+C)
    Corbomite = 3,
    // Linear 5: (r(T)+A)*(r(B)+C)
    Credits = 4,
    // Static: r(A)+B
    FixedRange = 5,
    // Exponent: A/M*T/e(M/B)*e(r(M)/B)
    Exponent = 6
}

public sealed record AlienFormulaDefinition(
    AlienFormulaMode Mode,
    int Multiplier,
    int FirstAdd,
    int SecondAdd)
{
    public void Validate(string name)
    {
        if (!Enum.IsDefined(Mode))
        {
            throw new ArgumentOutOfRangeException(name, $"Unknown alien formula mode {(int)Mode}.");
        }

        if (Mode == AlienFormulaMode.Corbomite && Multiplier == 0)
        {
            throw new ArgumentOutOfRangeException(name, "Corbomite formula divisor cannot be zero.");
        }

        if (Mode == AlienFormulaMode.Exponent && FirstAdd == 0)
        {
            throw new ArgumentOutOfRangeException(name, "Exponent formula divisor cannot be zero.");
        }
    }
}

public sealed record AlienShipEligibilityDays(
    int Combat2 = 0,
    int Combat3 = 0,
    int Combat4 = 0,
    int Cargo2 = 0,
    int Cargo3 = 0,
    int Cargo4 = 0,
    int Transport2 = 0,
    int Transport3 = 0,
    int Transport4 = 0,
    int Scout2 = 0,
    int Scout3 = 0,
    int Scout4 = 0)
{
    [JsonIgnore]
    public IReadOnlyList<int> InRecordOrder =>
    [
        Combat2, Combat3, Combat4,
        Cargo2, Cargo3, Cargo4,
        Transport2, Transport3, Transport4,
        Scout2, Scout3, Scout4
    ];

    public void Validate()
    {
        if (InRecordOrder.Any(day => day < 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(AlienShipEligibilityDays),
                "Alien ship eligibility days cannot be negative.");
        }
    }
}

public sealed record AlienShipSelectionDefinition(
    bool GeneralShips,
    bool AlienShips,
    bool SpecificShips,
    string ShipRaceId = "",
    string ShipFile = "",
    string FallbackShipType = "Standard Issue",
    AlienShipEligibilityDays? EligibilityDays = null,
    IReadOnlyList<int>? SpecificShipCategoryNumbers = null)
{
    [JsonIgnore]
    public AlienShipEligibilityDays EffectiveEligibilityDays => EligibilityDays ?? new();

    [JsonIgnore]
    public IReadOnlyList<int> EffectiveSpecificShipCategoryNumbers =>
        SpecificShipCategoryNumbers ?? [];

    public void Validate()
    {
        if (!GeneralShips && !AlienShips && !SpecificShips)
        {
            throw new ArgumentException("An alien race must enable at least one ship source.");
        }

        if (string.IsNullOrWhiteSpace(FallbackShipType))
        {
            throw new ArgumentException("Alien fallback ship type cannot be empty.");
        }

        if (EffectiveSpecificShipCategoryNumbers.Count > 28 ||
            EffectiveSpecificShipCategoryNumbers.Any(category => category is < 0 or > ushort.MaxValue))
        {
            throw new ArgumentOutOfRangeException(
                nameof(SpecificShipCategoryNumbers),
                "An alien specific-ship list can contain at most 28 SHIPD category numbers.");
        }

        EffectiveEligibilityDays.Validate();
    }
}

public sealed record AlienNameGeneratorDefinition(
    bool BuildName = true,
    int Names = 2,
    string Title = "",
    bool TitleSpace = true,
    int MiddlePercent = 25,
    int EndPercent = 100,
    bool Repeats = false,
    int RepeatPercent = 25,
    IReadOnlyList<string>? Start = null,
    IReadOnlyList<string>? Middle = null,
    IReadOnlyList<string>? End = null,
    IReadOnlyList<string>? First = null,
    IReadOnlyList<string>? Last = null)
{
    [JsonIgnore]
    public IReadOnlyList<string> StartValues => Start ?? [];

    [JsonIgnore]
    public IReadOnlyList<string> MiddleValues => Middle ?? [];

    [JsonIgnore]
    public IReadOnlyList<string> EndValues => End ?? [];

    [JsonIgnore]
    public IReadOnlyList<string> FirstValues => First ?? [];

    [JsonIgnore]
    public IReadOnlyList<string> LastValues => Last ?? [];

    public void Validate(string name)
    {
        if (Names is < 1 or > 3 ||
            MiddlePercent is < 0 or > 100 ||
            EndPercent is < 0 or > 100 ||
            RepeatPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(name, "OpenTW name-generator counts or percentages are invalid.");
        }

        if (BuildName)
        {
            RequireValues(StartValues, name, "Start");
            if (MiddlePercent > 0)
            {
                RequireValues(MiddleValues, name, "Middle");
            }

            if (EndPercent > 0)
            {
                RequireValues(EndValues, name, "End");
            }
        }
        else
        {
            RequireValues(FirstValues, name, "First");
            if (Names == 3)
            {
                RequireValues(MiddleValues, name, "Middle");
            }

            if (Names > 1)
            {
                RequireValues(LastValues, name, "Last");
            }
        }
    }

    private static void RequireValues(IReadOnlyList<string> values, string name, string section)
    {
        if (values.Count == 0 || values.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException($"{name} requires non-empty [{section}] values.", name);
        }
    }
}

public sealed record AlienHomeworldDefinition(
    string Name,
    PlanetClass PlanetClass,
    int StartingCitadelLevel,
    int MinimumOuterSector,
    bool StartsWithPlanetaryShields = false,
    bool StartsWithInterdictor = false,
    int? PlanetCategoryNumber = null)
{
    public static AlienHomeworldDefinition FromDefenseLevel(
        string name,
        PlanetClass planetClass,
        int defenseLevel,
        int minimumOuterSector,
        int? planetCategoryNumber = null)
    {
        if (defenseLevel is < 0 or > 7)
        {
            throw new ArgumentOutOfRangeException(
                nameof(defenseLevel),
                "Alien homeworld defense level must be between 0 and 7.");
        }

        return new AlienHomeworldDefinition(
            name,
            planetClass,
            Math.Max(0, defenseLevel - 1),
            minimumOuterSector,
            StartsWithPlanetaryShields: defenseLevel >= 6,
            StartsWithInterdictor: defenseLevel >= 7,
            PlanetCategoryNumber: planetCategoryNumber);
    }

    public void ApplyStartingDefenses(PlanetInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        inventory.CitadelLevel = StartingCitadelLevel;
        if (StartingCitadelLevel >= 2)
        {
            inventory.QCannonPowerPercent = 99;
        }

        if (StartsWithPlanetaryShields)
        {
            inventory.HasPlanetaryShieldingSystem = true;
            inventory.PlanetaryShieldingPowerLevel = inventory.MaximumPlanetaryShields;
        }

        if (StartsWithInterdictor)
        {
            inventory.HasInterdictorGenerator = true;
            inventory.InterdictorActive = true;
        }
    }

    public void ApplyStartingInventory(PlanetInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        inventory.FuelOre = inventory.MaximumFuelOre;
        inventory.Organics = inventory.MaximumOrganics;
        inventory.Equipment = inventory.MaximumEquipment;
        inventory.FuelOreColonists = inventory.MaximumFuelOreColonists / 2;
        inventory.OrganicsColonists = inventory.MaximumOrganicsColonists / 2;
        inventory.EquipmentColonists = inventory.MaximumEquipmentColonists / 2;
        ApplyStartingDefenses(inventory);
    }

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ArgumentException("Alien homeworld name cannot be empty.");
        }

        if (!Enum.IsDefined(PlanetClass))
        {
            throw new ArgumentOutOfRangeException(nameof(PlanetClass));
        }

        if (StartingCitadelLevel is < 0 or > 6)
        {
            throw new ArgumentOutOfRangeException(
                nameof(StartingCitadelLevel),
                "Alien homeworld citadel level must be between 0 and 6.");
        }

        if (MinimumOuterSector < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinimumOuterSector),
                "Alien homeworld outer-sector minimum must be positive.");
        }

        if (PlanetCategoryNumber < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(PlanetCategoryNumber),
                "Alien homeworld planet category cannot be negative.");
        }
    }
}

public static class AlienRaceDefaults
{
    public const int ActionLatencyMilliseconds = 750;
}

public sealed record AlienRaceDefinition(
    string RaceId,
    string SingularName,
    string PluralName,
    AlienBehaviorProfile Behavior,
    AlienFormulaDefinition FighterFormula,
    AlienFormulaDefinition ShieldFormula,
    AlienFormulaDefinition HoldFormula,
    AlienFormulaDefinition ExperienceFormula,
    AlienFormulaDefinition CorbomiteFormula,
    AlienFormulaDefinition AlignmentFormula,
    AlienFormulaDefinition CreditFormula,
    AlienShipSelectionDefinition ShipSelection,
    AlienHomeworldDefinition? Homeworld = null,
    bool ShowsRank = true,
    string NameFile = "",
    AlienNameGeneratorDefinition? NameGenerator = null,
    AlienNameGeneratorDefinition? ShipNameGenerator = null,
    string LibramDescription = "",
    int ActionLatencyMilliseconds = AlienRaceDefaults.ActionLatencyMilliseconds,
    int MaximumRankDay = 0,
    string GoodRankFile = "",
    string EvilRankFile = "",
    IReadOnlyList<string>? GoodRankTitles = null,
    IReadOnlyList<string>? EvilRankTitles = null)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(RaceId) ||
            string.IsNullOrWhiteSpace(SingularName) ||
            string.IsNullOrWhiteSpace(PluralName))
        {
            throw new ArgumentException("Alien race id and names cannot be empty.");
        }

        ArgumentNullException.ThrowIfNull(Behavior);
        ArgumentNullException.ThrowIfNull(FighterFormula);
        ArgumentNullException.ThrowIfNull(ShieldFormula);
        ArgumentNullException.ThrowIfNull(HoldFormula);
        ArgumentNullException.ThrowIfNull(ExperienceFormula);
        ArgumentNullException.ThrowIfNull(CorbomiteFormula);
        ArgumentNullException.ThrowIfNull(AlignmentFormula);
        ArgumentNullException.ThrowIfNull(CreditFormula);
        ArgumentNullException.ThrowIfNull(ShipSelection);
        ArgumentNullException.ThrowIfNull(NameFile);
        ArgumentNullException.ThrowIfNull(GoodRankFile);
        ArgumentNullException.ThrowIfNull(EvilRankFile);
        ValidateBehavior();
        FighterFormula.Validate(nameof(FighterFormula));
        ShieldFormula.Validate(nameof(ShieldFormula));
        HoldFormula.Validate(nameof(HoldFormula));
        ExperienceFormula.Validate(nameof(ExperienceFormula));
        CorbomiteFormula.Validate(nameof(CorbomiteFormula));
        AlignmentFormula.Validate(nameof(AlignmentFormula));
        CreditFormula.Validate(nameof(CreditFormula));
        ShipSelection.Validate();
        Homeworld?.Validate();
        if (NameFile.Length > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(NameFile), "Legacy alien rank-file stems are limited to 8 characters.");
        }
        if (GoodRankFile.Length > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(GoodRankFile), "Alien good-rank file stems are limited to 8 characters.");
        }
        if (EvilRankFile.Length > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(EvilRankFile), "Alien evil-rank file stems are limited to 8 characters.");
        }
        if (MaximumRankDay is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumRankDay));
        }
        if (MaximumRankDay == 0 &&
            new[]
            {
                FighterFormula,
                ShieldFormula,
                HoldFormula,
                ExperienceFormula,
                CorbomiteFormula,
                AlignmentFormula,
                CreditFormula
            }.Any(formula => formula.Mode == AlienFormulaMode.Exponent))
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaximumRankDay),
                "Exponent alien formulas require a non-zero maximum-rank day.");
        }

        NameGenerator?.Validate(nameof(NameGenerator));
        ShipNameGenerator?.Validate(nameof(ShipNameGenerator));
        ValidateRankTitles(GoodRankTitles, nameof(GoodRankTitles));
        ValidateRankTitles(EvilRankTitles, nameof(EvilRankTitles));
        if (ActionLatencyMilliseconds is < 0 or > 60_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ActionLatencyMilliseconds),
                "Alien action latency must be between 0 and 60,000 milliseconds.");
        }
    }

    private static void ValidateRankTitles(IReadOnlyList<string>? titles, string name)
    {
        if (titles is null)
        {
            return;
        }

        if (titles.Count > byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(name, "Alien rank files can contain at most 255 titles.");
        }

        if (titles.Any(title => string.IsNullOrWhiteSpace(title) || title.Length > 25))
        {
            throw new ArgumentOutOfRangeException(name, "Alien rank titles must contain 1 to 25 characters.");
        }
    }

    private void ValidateBehavior()
    {
        if (Behavior.StartingPopulation < 0 ||
            Behavior.MaximumPopulation < Behavior.StartingPopulation ||
            Behavior.StartingPopulationDay < 0 ||
            Behavior.MaximumPopulationDay < Behavior.StartingPopulationDay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Behavior),
                "Alien population counts and day thresholds are inconsistent.");
        }

        if (Behavior.MovementChanceDenominator < 1 ||
            Behavior.AnomalyChanceDenominator < 1 ||
            Behavior.ExplorationProbabilityPercent is < 0 or > 100 ||
            Behavior.RobProfitPercent is < 0 or > 100 ||
            Behavior.FleetSize < 1 ||
            Behavior.AssaultSize is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(Behavior), "Alien behavior values are out of range.");
        }
    }
}
