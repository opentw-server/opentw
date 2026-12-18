namespace OpenTW.Core;

public sealed record OpenTwConfigurationTransition(
    bool Changed,
    DateTimeOffset AppliedAtUtc,
    IReadOnlyList<string> Effects);

public sealed record OpenTwConfigurationSnapshot(
    string Key,
    string Name,
    string Description,
    UniverseGenerationSettings? GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices,
    IReadOnlyList<ShipClassDefinition> ShipClasses,
    IReadOnlyList<PlanetClassDefinition> PlanetClasses,
    IReadOnlyList<AlienRaceDefinition> AlienRaces,
    string? UndergroundPassword,
    IReadOnlyList<AlienRaceDefinition>? ActiveAlienRaces = null);

public sealed partial class OpenTwGame
{
    public OpenTwConfigurationSnapshot CaptureConfiguration(bool includeSecrets = false)
    {
        lock (_executionGate)
        {
            return new(Key, Name, Description, GenerationSettings, OwnGameplayRules(_gameplayRules),
                _refitPrices, _shipCatalog, _planetCatalog, ConfiguredAlienRaces,
                includeSecrets ? _undergroundPassword : null, _alienRaceDefinitions);
        }
    }

    private static IReadOnlyList<T> OwnList<T>(IEnumerable<T> items) => Array.AsReadOnly(items.ToArray());

    private static GameplayRuleSettings OwnGameplayRules(GameplayRuleSettings rules) =>
        rules.AccessSchedule is null ? rules : rules with { AccessSchedule = rules.AccessSchedule.ToArray() };

    private static UniverseGenerationSettings? OwnGenerationSettings(UniverseGenerationSettings? settings) =>
        settings is null ? null : settings with
        {
            AlienRaces = settings.AlienRaces is null ? null : OwnList(settings.AlienRaces.Select(OwnAlienDefinition)),
            ShipClasses = settings.ShipClasses is null ? null : OwnList(settings.ShipClasses),
            PlanetClasses = settings.PlanetClasses is null ? null : OwnList(settings.PlanetClasses.Select(OwnPlanetDefinition))
        };

    private static PlanetClassDefinition OwnPlanetDefinition(PlanetClassDefinition definition) => definition with
    {
        CitadelUpgradeDays = OwnList(definition.CitadelUpgradeDays),
        CitadelUpgradeColonists = definition.CitadelUpgradeColonists is null ? null : OwnList(definition.CitadelUpgradeColonists),
        CitadelUpgradeFuelOre = definition.CitadelUpgradeFuelOre is null ? null : OwnList(definition.CitadelUpgradeFuelOre),
        CitadelUpgradeOrganics = definition.CitadelUpgradeOrganics is null ? null : OwnList(definition.CitadelUpgradeOrganics),
        CitadelUpgradeEquipment = definition.CitadelUpgradeEquipment is null ? null : OwnList(definition.CitadelUpgradeEquipment)
    };

    private static AlienRaceDefinition OwnAlienDefinition(AlienRaceDefinition definition) => definition with
    {
        ShipSelection = definition.ShipSelection with
        {
            SpecificShipCategoryNumbers = definition.ShipSelection.SpecificShipCategoryNumbers is null
                ? null : OwnList(definition.ShipSelection.SpecificShipCategoryNumbers)
        },
        NameGenerator = OwnNameGenerator(definition.NameGenerator),
        ShipNameGenerator = OwnNameGenerator(definition.ShipNameGenerator),
        GoodRankTitles = definition.GoodRankTitles is null ? null : OwnList(definition.GoodRankTitles),
        EvilRankTitles = definition.EvilRankTitles is null ? null : OwnList(definition.EvilRankTitles)
    };

    private static AlienNameGeneratorDefinition? OwnNameGenerator(AlienNameGeneratorDefinition? definition) => definition is null ? null : definition with
    {
        Start = definition.Start is null ? null : OwnList(definition.Start),
        Middle = definition.Middle is null ? null : OwnList(definition.Middle),
        End = definition.End is null ? null : OwnList(definition.End),
        First = definition.First is null ? null : OwnList(definition.First),
        Last = definition.Last is null ? null : OwnList(definition.Last)
    };

    public OpenTwConfigurationTransition ApplyConfigurationLive(
        string name,
        UniverseGenerationSettings? generationSettings,
        GameplayRuleSettings gameplayRules,
        RefitPriceSettings refitPrices,
        string undergroundPassword,
        string? description = null)
    {
        ArgumentNullException.ThrowIfNull(gameplayRules);
        ArgumentNullException.ThrowIfNull(refitPrices);
        var updatedName = string.IsNullOrWhiteSpace(name) ? Name : name.Trim();
        var updatedDescription = description is null
            ? Description
            : NormalizeGameDescription(description);
        var updatedRules = OwnGameplayRules(gameplayRules.UpgradeToCurrent());
        generationSettings = OwnGenerationSettings(generationSettings);
        generationSettings?.Validate();
        updatedRules.Validate();
        refitPrices.Validate();
        var normalizedPassword = ValidateAndNormalizeUndergroundPassword(undergroundPassword);
        var appliedAtUtc = _timeProvider.GetUtcNow();
        var effects = new List<string>();

        lock (_executionGate)
        {
            var nextShipCatalog = generationSettings?.ShipClasses is { Count: > 0 } plannedShips
                ? plannedShips
                : GenerationSettings?.ShipClasses is { Count: > 0 } ? DefaultShipClasses : _shipCatalog;
            ValidateDefaultShip(updatedRules, nextShipCatalog);
            var previousRules = _gameplayRules;
            var previousGeneration = GenerationSettings;
            var capacityLimitsChanged = CapacityLimitsChanged(
                previousGeneration,
                generationSettings);
            var nextRebangPlanChanged = NextRebangPlanChanged(
                previousGeneration,
                generationSettings);

            if (!Name.Equals(updatedName, StringComparison.Ordinal))
            {
                Name = updatedName;
                effects.Add("name");
            }

            if (!Description.Equals(updatedDescription, StringComparison.Ordinal))
            {
                Description = updatedDescription;
                effects.Add("description");
            }

            if (previousRules.HighScoreUpdateMode != updatedRules.HighScoreUpdateMode ||
                previousRules.HighScoreDisplayType != updatedRules.HighScoreDisplayType)
            {
                _cachedHighScoreReport = null;
                _cachedHighScoreAtUtc = default;
                effects.Add("high-score-cache");
            }

            if (previousRules.RankingsUpdateMode != updatedRules.RankingsUpdateMode ||
                previousRules.RankingsDisplayType != updatedRules.RankingsDisplayType)
            {
                _cachedRankingsReport = null;
                _cachedRankingsAtUtc = default;
                _cachedRankingsShowValues = false;
                effects.Add("rankings-cache");
            }

            if (TurnPolicyChanged(previousRules, updatedRules))
            {
                foreach (var player in _players.Values.Where(player => !player.IsAlien))
                {
                    if (updatedRules.UnlimitedTurns)
                    {
                        player.Turns = -1;
                    }
                    else if (previousRules.UnlimitedTurns || player.Turns < 0)
                    {
                        player.Turns = updatedRules.TurnsPerDay;
                    }
                    else
                    {
                        player.Turns = Math.Min(player.Turns, updatedRules.MaximumBankedTurns);
                    }

                    player.LastTurnAccrualAtUtc = appliedAtUtc;
                }
                effects.Add("turn-policy");
            }

            if (previousRules.PortProductionMaximum != updatedRules.PortProductionMaximum)
            {
                ApplyPortProductionMaximumLive(updatedRules.PortProductionMaximum);
                effects.Add("port-capacity");
            }

            lock (_planetaryEconomyLock)
            {
                _terraColonists = Math.Min(
                    _terraColonists,
                    updatedRules.MaximumTerraColonists);
                if (previousRules.TerraColonistRegenerationMode !=
                        updatedRules.TerraColonistRegenerationMode ||
                    previousRules.TerraColonistRegenerationRate !=
                        updatedRules.TerraColonistRegenerationRate)
                {
                    _terraColonistRegenerationRemainder = 0;
                    effects.Add("terra-regeneration");
                }
            }

            var configuredAlienRaces = generationSettings?.AlienRaces;
            if (configuredAlienRaces is { Count: > 0 })
            {
                var revisedRaces = _alienRaceDefinitions
                    .Select(active =>
                    {
                        var configured = configuredAlienRaces.FirstOrDefault(candidate =>
                            candidate.RaceId.Equals(
                                active.RaceId,
                                StringComparison.OrdinalIgnoreCase));
                        // Preserve removed races until rebang so an already-running alien
                        // can finish safely, but replace every retained definition in full.
                        return configured ?? active;
                    })
                    .Concat(configuredAlienRaces.Where(configured =>
                        !_alienRaceDefinitions.Any(active => active.RaceId.Equals(
                            configured.RaceId,
                            StringComparison.OrdinalIgnoreCase))))
                    .ToArray();
                if (!_alienRaceDefinitions.SequenceEqual(revisedRaces))
                {
                    _alienRaceDefinitions = Array.AsReadOnly(revisedRaces);
                    effects.Add("alien-catalog");
                }
            }

            if (generationSettings?.ShipClasses is { Count: > 0 } revisedShips)
            {
                _shipCatalog = OwnList(revisedShips);
                _shipNameMarkupByName = CreateShipMarkupIndex(_shipCatalog);
                effects.Add("ship-catalog");
            }
            else if (GenerationSettings?.ShipClasses is { Count: > 0 })
            {
                _shipCatalog = OwnList(DefaultShipClasses);
                _shipNameMarkupByName = CreateShipMarkupIndex(_shipCatalog);
                effects.Add("ship-catalog-defaults");
            }

            if (generationSettings?.PlanetClasses is { Count: > 0 } revisedPlanets)
            {
                ApplyPlanetCatalogLive(revisedPlanets);
                _planetCatalog = OwnList(revisedPlanets);
                _planetNameMarkupByName = CreatePlanetMarkupIndex(_planetCatalog);
                effects.Add("planet-catalog");
            }
            else if (GenerationSettings?.PlanetClasses is { Count: > 0 })
            {
                ApplyPlanetCatalogLive(DefaultPlanetClasses);
                _planetCatalog = OwnList(DefaultPlanetClasses.Select(OwnPlanetDefinition));
                _planetNameMarkupByName = CreatePlanetMarkupIndex(_planetCatalog);
                effects.Add("planet-catalog-defaults");
            }

            if (previousGeneration != generationSettings)
            {
                GenerationSettings = generationSettings;
                if (capacityLimitsChanged)
                {
                    effects.Add("capacity-limits");
                }
                if (nextRebangPlanChanged)
                {
                    effects.Add("next-rebang-plan");
                }
            }

            if (_gameplayRules with { AccessSchedule = null } != updatedRules with { AccessSchedule = null } ||
                !(_gameplayRules.AccessSchedule ?? []).SequenceEqual(updatedRules.AccessSchedule ?? []))
            {
                _gameplayRules = updatedRules;
                effects.Add("gameplay-rules");
            }

            if (_refitPrices != refitPrices)
            {
                _refitPrices = refitPrices;
                _hardwareCatalog = CreateHardwareCatalog(_refitPrices);
                effects.Add("refit-prices");
            }

            if (!_undergroundPassword.Equals(
                    normalizedPassword,
                    StringComparison.Ordinal))
            {
                _undergroundPassword = normalizedPassword;
                effects.Add("underground-password");
            }
        }

        return new OpenTwConfigurationTransition(
            effects.Count > 0,
            appliedAtUtc,
            effects);
    }

    public void ConfigureDescription(string? description)
    {
        var normalized = NormalizeGameDescription(description);
        lock (_executionGate)
        {
            Description = normalized;
        }
    }

    private static string NormalizeGameDescription(string? description)
    {
        const int maximumLength = 65_536;
        var normalized = (description ?? string.Empty).ReplaceLineEndings("\r\n").Trim();
        if (normalized.Length > maximumLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(description),
                $"Game description cannot exceed {maximumLength:N0} characters.");
        }

        return normalized;
    }

    private static bool CapacityLimitsChanged(
        UniverseGenerationSettings? previous,
        UniverseGenerationSettings? updated) =>
        previous?.MaximumUsers != updated?.MaximumUsers ||
        previous?.AllowBuyouts != updated?.AllowBuyouts ||
        previous?.MaximumShips != updated?.MaximumShips ||
        previous?.MaximumPlanets != updated?.MaximumPlanets ||
        previous?.MaximumShipsPerCorporation != updated?.MaximumShipsPerCorporation ||
        previous?.MaximumPlanetsPerCorporation != updated?.MaximumPlanetsPerCorporation ||
        previous?.MaximumShipsPerUser != updated?.MaximumShipsPerUser ||
        previous?.MaximumPlanetsPerUser != updated?.MaximumPlanetsPerUser;

    private static bool NextRebangPlanChanged(
        UniverseGenerationSettings? previous,
        UniverseGenerationSettings? updated) =>
        RebangPlanOnly(previous) != RebangPlanOnly(updated);

    private static UniverseGenerationSettings? RebangPlanOnly(
        UniverseGenerationSettings? settings) => settings is null
        ? null
        : settings with
        {
            MaximumUsers = 0,
            AllowBuyouts = false,
            MaximumShips = 0,
            MaximumPlanets = 0,
            MaximumShipsPerCorporation = 0,
            MaximumPlanetsPerCorporation = 0,
            MaximumShipsPerUser = 0,
            MaximumPlanetsPerUser = 0,
            AlienRaces = null,
            ShipClasses = null,
            PlanetClasses = null
        };

    private static string ValidateAndNormalizeUndergroundPassword(string password)
    {
        var candidate = password ?? string.Empty;
        if (candidate.Length is < 1 or > 25 || candidate.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Underground password must contain 1 to 25 printable characters.",
                nameof(password));
        }

        return NormalizeClassicStringInput(candidate, 25, uppercase: true);
    }

    private static bool TurnPolicyChanged(
        GameplayRuleSettings previous,
        GameplayRuleSettings updated) =>
        previous.TurnsPerDay != updated.TurnsPerDay ||
        previous.TurnAccumulationDays != updated.TurnAccumulationDays ||
        previous.UnlimitedTurns != updated.UnlimitedTurns;

    private void ApplyPortProductionMaximumLive(int updatedMaximum)
    {
        foreach (var port in _sectors.Values
                     .Select(sector => sector.Port)
                     .Where(port => port is not null)
                     .Cast<PortInfo>())
        {
            var fuelMaximum = Math.Min(port.FuelOreMaximum, updatedMaximum);
            var organicsMaximum = Math.Min(port.OrganicsMaximum, updatedMaximum);
            var equipmentMaximum = Math.Min(port.EquipmentMaximum, updatedMaximum);
            port.MaximumProduct = updatedMaximum;
            port.FuelOreMaximum = fuelMaximum;
            port.OrganicsMaximum = organicsMaximum;
            port.EquipmentMaximum = equipmentMaximum;
            port.FuelOre = Math.Min(port.FuelOre, fuelMaximum);
            port.Organics = Math.Min(port.Organics, organicsMaximum);
            port.Equipment = Math.Min(port.Equipment, equipmentMaximum);
        }
    }

    private void ApplyPlanetCatalogLive(
        IReadOnlyList<PlanetClassDefinition> revisedPlanets)
    {
        lock (_planetaryEconomyLock)
        {
            var now = _timeProvider.GetUtcNow();
            foreach (var sector in _sectors.Values)
            {
                for (var index = 0; index < sector.Planets.Count; index++)
                {
                    var inventory = sector.GetPlanetInventoryAt(index);
                    // Settle the elapsed time before the new catalog takes effect.
                    AdvancePlanetaryTreasuryInterest(inventory, now);
                    if (inventory.PlanetCategoryNumber is not { } category)
                    {
                        continue;
                    }

                    var definition = revisedPlanets.FirstOrDefault(candidate =>
                        candidate.CategoryNumber == category);
                    if (definition is not null)
                    {
                        inventory.ApplyClassDefinition(definition);
                    }
                }
            }
        }
    }

    private static IReadOnlyDictionary<string, string> CreateShipMarkupIndex(
        IReadOnlyList<ShipClassDefinition> catalog) =>
        catalog
            .Where(ship => !string.IsNullOrEmpty(ship.NameMarkup))
            .ToDictionary(
                ship => ship.Name,
                ship => ship.NameMarkup!,
                StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyDictionary<string, string> CreatePlanetMarkupIndex(
        IReadOnlyList<PlanetClassDefinition> catalog) =>
        catalog
            .Where(planet => !string.IsNullOrEmpty(planet.NameMarkup))
            // Names are display labels, not category identities. Name-only
            // rendering uses the first styled match, as the prefix lookup does.
            .GroupBy(planet => planet.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.First().NameMarkup,
                StringComparer.OrdinalIgnoreCase);
}
