namespace OpenTW.Core;

public sealed record UniverseGenerationSettings(
    int SectorCount = 1_000,
    int Seed = 1,
    int AverageWarpsTimes100 = 350,
    int PortPercent = 40,
    int PlanetPercent = 20,
    int MaximumCourseLength = 20,
    int InitialPortPopulationPercent = 95,
    int TwoWayWarpDensityPercent = 30,
    int OneWayWarpDensityPercent = 3,
    int BubbleCount = 0,
    int MinimumBubbleSize = 100,
    int MaximumBubbleSize = 900,
    int MinimumBubbleLinks = 1,
    int MaximumBubbleLinks = 4,
    int MinimumLinkTunnelDepth = 0,
    int MaximumLinkTunnelDepth = 0,
    string FerrengalPlacement = "Maybe",
    int MaximumUsers = 200,
    int MaximumShips = 800,
    IReadOnlyList<AlienRaceDefinition>? AlienRaces = null,
    IReadOnlyList<ShipClassDefinition>? ShipClasses = null,
    IReadOnlyList<PlanetClassDefinition>? PlanetClasses = null,
    int MaximumPlanets = 0,
    int ClassNinePortCount = 0,
    int ProtectedFedSpaceSectorCount = 10,
    bool StardockAdjacentToTerra = false,
    bool AllowBuyouts = false,
    int MaximumShipsPerCorporation = 2_000,
    int MaximumPlanetsPerCorporation = 10_000,
    int MaximumShipsPerUser = 500,
    int MaximumPlanetsPerUser = 5_000,
    int SpecialPortFirepowerPercent = 100)
{
    public const int MinimumSectorCount = 13;
    public const int MaximumSectorCount = 1_000_000;
    public const int MaximumWarpsPerSector = 6;
    public const int DefaultMaximumShipsPerCorporation = 2_000;
    public const int DefaultMaximumPlanetsPerCorporation = 10_000;
    public const int DefaultMaximumShipsPerUser = 500;
    public const int DefaultMaximumPlanetsPerUser = 5_000;

    public UniverseGenerationSettings UpgradeToCurrent()
    {
        return this with
        {
            MaximumUsers = MaximumUsers == 0 ? 200 : MaximumUsers,
            MaximumShips = MaximumShips == 0 ? 800 : MaximumShips,
            MaximumShipsPerCorporation = MaximumShipsPerCorporation == 0
                ? DefaultMaximumShipsPerCorporation
                : MaximumShipsPerCorporation,
            MaximumPlanetsPerCorporation = MaximumPlanetsPerCorporation == 0
                ? DefaultMaximumPlanetsPerCorporation
                : MaximumPlanetsPerCorporation,
            MaximumShipsPerUser = MaximumShipsPerUser == 0
                ? DefaultMaximumShipsPerUser
                : MaximumShipsPerUser,
            MaximumPlanetsPerUser = MaximumPlanetsPerUser == 0
                ? DefaultMaximumPlanetsPerUser
                : MaximumPlanetsPerUser
        };
    }

    public void Validate()
    {
        if (SectorCount is < MinimumSectorCount or > MaximumSectorCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SectorCount),
                $"Sector count must be between {MinimumSectorCount:N0} and {MaximumSectorCount:N0}.");
        }

        // Retained in persisted settings so older OpenTW games remain importable.
        if (AverageWarpsTimes100 is < 200 or > 600)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AverageWarpsTimes100),
                "Legacy average warps must be between 2.00 and 6.00.");
        }

        ValidatePercent(PortPercent, nameof(PortPercent));
        ValidatePercent(PlanetPercent, nameof(PlanetPercent));
        ValidatePercent(InitialPortPopulationPercent, nameof(InitialPortPopulationPercent));

        if (MaximumPlanets < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaximumPlanets),
                "Maximum planets must be zero (derive from planet density) or greater.");
        }

        if (ProtectedFedSpaceSectorCount is < 10 ||
            ProtectedFedSpaceSectorCount > SectorCount - ResolveClassNinePortCount() - 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ProtectedFedSpaceSectorCount),
                "Protected FedSpace must contain sectors 1 through 10 and leave room for " +
                "every Class 9 port, Rylos, and Alpha Centauri.");
        }

        if (ClassNinePortCount < 0 ||
            ResolveClassNinePortCount() > SectorCount - ProtectedFedSpaceSectorCount - 2)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ClassNinePortCount),
                "Class 9 port count must be zero (automatic) or leave room for protected " +
                "FedSpace, Rylos, and Alpha Centauri.");
        }

        if (MaximumCourseLength != 0 && MaximumCourseLength is < 20 or > 255)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaximumCourseLength),
                "Maximum course length must be 0 (automatic) or between 20 and 255.");
        }

        if (TwoWayWarpDensityPercent is < 0 or > 200)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TwoWayWarpDensityPercent),
                "Two-way warp density must be between 0 and 200 percent.");
        }

        if (OneWayWarpDensityPercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(OneWayWarpDensityPercent),
                "One-way warp density must be between 0 and 100 percent.");
        }

        if (BubbleCount is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(BubbleCount), "Bubble count must be between 0 and 100.");
        }

        if (MinimumBubbleSize < 1 || MaximumBubbleSize < MinimumBubbleSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinimumBubbleSize),
                "Bubble sizes must be positive and the maximum cannot be smaller than the minimum.");
        }

        if (MinimumBubbleLinks is < 1 or > 100 ||
            MaximumBubbleLinks < MinimumBubbleLinks ||
            MaximumBubbleLinks > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinimumBubbleLinks),
                "Bubble links must be between 1 and 100 and the maximum cannot be smaller than the minimum.");
        }

        if (MinimumLinkTunnelDepth < 0 ||
            MaximumLinkTunnelDepth < MinimumLinkTunnelDepth ||
            MaximumLinkTunnelDepth > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinimumLinkTunnelDepth),
                "Tunnel depths must be between 0 and 100 and the maximum cannot be smaller than the minimum.");
        }

        if (!FerrengalPlacement.Equals("Yes", StringComparison.OrdinalIgnoreCase) &&
            !FerrengalPlacement.Equals("No", StringComparison.OrdinalIgnoreCase) &&
            !FerrengalPlacement.Equals("Maybe", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentOutOfRangeException(
                nameof(FerrengalPlacement),
                "Ferrengal placement must be Yes, No, or Maybe.");
        }

        if (MaximumShips < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaximumShips),
                "Maximum ships must be at least 1.");
        }

        if (MaximumUsers < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MaximumUsers),
                "Maximum users must be at least 1.");
        }

        ValidateOwnerLimit(
            MaximumShipsPerCorporation,
            nameof(MaximumShipsPerCorporation),
            "Maximum ships per corporation");
        ValidateOwnerLimit(
            MaximumPlanetsPerCorporation,
            nameof(MaximumPlanetsPerCorporation),
            "Maximum planets per corporation");
        ValidateOwnerLimit(
            MaximumShipsPerUser,
            nameof(MaximumShipsPerUser),
            "Maximum ships per user");
        ValidateOwnerLimit(
            MaximumPlanetsPerUser,
            nameof(MaximumPlanetsPerUser),
            "Maximum planets per user");

        if (SpecialPortFirepowerPercent != 0 &&
            SpecialPortFirepowerPercent is < 10 or > 1_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SpecialPortFirepowerPercent),
                "Special port firepower must be zero (invincible) or between 10 and 1,000 percent.");
        }

        if (AlienRaces is { Count: > 0 })
        {
            var raceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var raceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var race in AlienRaces)
            {
                ArgumentNullException.ThrowIfNull(race);
                race.Validate();
                if (!raceIds.Add(race.RaceId) || !raceNames.Add(race.SingularName))
                {
                    throw new ArgumentException(
                        $"Alien race '{race.SingularName}' has a duplicate id or singular name.",
                        nameof(AlienRaces));
                }
            }
        }

        if (ShipClasses is { Count: > 0 })
        {
            var shipKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var shipNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ship in ShipClasses)
            {
                ArgumentNullException.ThrowIfNull(ship);
                ship.Validate();
                var catalogIdentity = $"{ship.CatalogPage}:{ship.Key}";
                if (!shipKeys.Add(catalogIdentity) || !shipNames.Add(ship.Name))
                {
                    throw new ArgumentException(
                        $"Ship class '{ship.Name}' has a duplicate name or page/key identity.",
                        nameof(ShipClasses));
                }
            }

            if (!ShipClasses.Any(ship => ship.IsEscapePod))
            {
                throw new ArgumentException(
                    "A custom ship catalog must contain an escape-pod class.",
                    nameof(ShipClasses));
            }
        }

        if (PlanetClasses is { Count: > 0 })
        {
            PlanetClassDefinition.ValidateCatalog(PlanetClasses);
        }

        // BIGBANG accepts an edit whose requested bubble count cannot fit. During
        // generation it stops at the last bubble that leaves 100 main sectors.
    }

    public long ResolveMaximumPlanetCount() => ResolveMaximumPlanetCount(SectorCount);

    public int ResolveClassNinePortCount() => ClassNinePortCount > 0
        ? ClassNinePortCount
        : Math.Max(1, SectorCount / 20_000);

    public long ResolveMaximumPlanetCount(int sectorCount)
    {
        if (sectorCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sectorCount));
        }

        return MaximumPlanets > 0
            ? MaximumPlanets
            : (long)sectorCount * PlanetPercent / 100;
    }

    private static void ValidatePercent(int value, string parameterName)
    {
        if (value is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(parameterName, "Percentage must be between 0 and 100.");
        }
    }

    private static void ValidateOwnerLimit(int value, string parameterName, string label)
    {
        if (value < 1)
        {
            throw new ArgumentOutOfRangeException(parameterName, label + " must be at least 1.");
        }
    }
}

public sealed partial class OpenTwGame
{
    private static readonly int[][] RequiredFedSpaceWarps =
    [
        [1, 2, 3, 4, 5, 6],
        [0, 2, 6, 7, 8, 9],
        [0, 1, 3],
        [0, 2, 4],
        [0, 3, 5],
        [0, 4, 6],
        [0, 1, 5, 7],
        [1, 6],
        [1, 9],
        [1, 8]
    ];

    public static OpenTwGame CreateGenerated(
        string key,
        string name,
        UniverseGenerationSettings settings,
        TimeProvider? timeProvider = null,
        Func<int, int, int>? randomNext = null,
        RefitPriceSettings? refitPrices = null,
        GameplayRuleSettings? gameplayRules = null)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Game key cannot be empty.", nameof(key));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Game name cannot be empty.", nameof(name));
        }

        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        gameplayRules?.Validate();

        var generated = GenerateSectors(
            settings,
            gameplayRules?.MaximumPlanetsPerSector ??
                GameplayRuleSettings.DefaultMaximumPlanetsPerSector,
            gameplayRules?.PortProductionMaximum ??
                GameplayRuleSettings.DefaultPortProductionMaximum);
        var resolvedSettings = settings with
        {
            BubbleCount = generated.ActualBubbleCount,
            MaximumCourseLength = settings.MaximumCourseLength == 0
                ? generated.MaximumCourseLength
                : settings.MaximumCourseLength
        };
        return new OpenTwGame(
            key.Trim(),
            name.Trim(),
            generated.Sectors,
            timeProvider,
            randomNext,
            refitPrices,
            resolvedSettings,
            gameplayRules);
    }

    private static GeneratedUniverse GenerateSectors(
        UniverseGenerationSettings settings,
        int maximumPlanetsPerSector,
        int portProductionMaximum)
    {
        var random = new DelphiUniverseRandom(settings.Seed);
        var bubbleRandom = new DelphiUniverseRandom(settings.Seed);
        var adjacency = Enumerable.Range(0, settings.SectorCount)
            .Select(_ => new HashSet<int>())
            .ToArray();
        var layout = BuildRegionLayout(settings, random, bubbleRandom);

        if (settings.ProtectedFedSpaceSectorCount > 10)
        {
            var protectedRegion = new Region(0, settings.ProtectedFedSpaceSectorCount);
            var outerMainRegion = new Region(
                settings.ProtectedFedSpaceSectorCount,
                layout.Main.Count - settings.ProtectedFedSpaceSectorCount);
            GenerateRegion(adjacency, protectedRegion, settings, random);
            GenerateRegion(adjacency, outerMainRegion, settings, random);
            ConnectRegions(adjacency, protectedRegion, outerMainRegion, random);
        }
        else
        {
            // Keep the legacy default generation path and its seeded topology stable.
            GenerateRegion(adjacency, layout.Main, settings, random);
        }
        foreach (var bubble in layout.Bubbles)
        {
            GenerateRegion(adjacency, bubble.Region, settings, random);
        }

        ConnectBubbles(
            adjacency,
            layout,
            settings.ProtectedFedSpaceSectorCount,
            random);
        ApplyFedSpaceWarpRules(adjacency, random);
        RepairDisconnectedSectors(
            adjacency,
            new Region(0, settings.SectorCount),
            random,
            preserveRequiredFedSpaceWarps: true);
        if (settings.ProtectedFedSpaceSectorCount > 10)
        {
            RepairExpandedFedSpaceConnectivity(
                adjacency,
                settings.ProtectedFedSpaceSectorCount,
                random);
        }

        var stardockIndexes = SelectStardockSectors(
            adjacency,
            layout.Main,
            settings.ResolveClassNinePortCount(),
            settings.ProtectedFedSpaceSectorCount,
            random);
        foreach (var index in stardockIndexes)
        {
            EnsureSixWaySector(
                adjacency,
                index,
                settings.ProtectedFedSpaceSectorCount,
                random);
        }

        var stardockIndex = stardockIndexes[0];
        if (settings.StardockAdjacentToTerra)
        {
            ApplyStardockAdjacentToTerra(
                adjacency, stardockIndex, settings.ProtectedFedSpaceSectorCount);
        }
        var stardockIndexSet = stardockIndexes.ToHashSet();
        var specialPortCandidates = Enumerable.Range(
                settings.ProtectedFedSpaceSectorCount,
                layout.Main.Count - settings.ProtectedFedSpaceSectorCount)
            .Where(index => !stardockIndexSet.Contains(index))
            .ToArray();
        if (specialPortCandidates.Length < 2)
        {
            throw new InvalidOperationException(
                "The main universe does not have room for the requested Class 9 ports, Rylos, " +
                "and Alpha Centauri.");
        }
        random.Shuffle(specialPortCandidates);
        var rylosIndex = specialPortCandidates[0];
        var alphaCentauriIndex = specialPortCandidates[1];
        var fedspaceHomeworldExclusions = Enumerable.Range(
                0,
                settings.ProtectedFedSpaceSectorCount)
            .Concat(stardockIndexes)
            .Append(rylosIndex)
            .Append(alphaCentauriIndex)
            .Distinct()
            .ToArray();
        var alienHomeworldCount = GetAlienHomeworldSeeds(settings).Count;
        var requiredHomeworldSectors =
            (alienHomeworldCount + maximumPlanetsPerSector - 1) / maximumPlanetsPerSector;
        var protectedSectorIndexes =
            settings.SectorCount - fedspaceHomeworldExclusions.Length >= requiredHomeworldSectors
                ? fedspaceHomeworldExclusions
                : [0, .. stardockIndexes, rylosIndex, alphaCentauriIndex];
        var homeworldsBySector = PlaceAlienHomeworlds(
            settings,
            layout,
            random,
            maximumPlanetsPerSector,
            protectedSectorIndexes);

        var ordinaryPortCount = ResolveInitialOrdinaryPortCount(
            settings.SectorCount,
            settings.PortPercent,
            settings.InitialPortPopulationPercent,
            fixedPopulationCount: 3 + stardockIndexes.Length);
        var generatedPortsBySector = PlaceInitialOrdinaryPorts(
            settings,
            ordinaryPortCount,
            random,
            excluded: [0, .. stardockIndexes, rylosIndex, alphaCentauriIndex],
            portProductionMaximum);

        var sectors = new Dictionary<long, Sector>(settings.SectorCount);
        for (var index = 0; index < settings.SectorCount; index++)
        {
            var sectorId = index + 1L;
            var warps = adjacency[index]
                .Select(destination => destination + 1L)
                .Order()
                .ToArray();

            if (sectorId == 1)
            {
                sectors[sectorId] = new Sector(
                    sectorId,
                    "in The Federation",
                    warps,
                    new PortInfo("Sol", 0, "Special")
                    {
                        MaximumProduct = portProductionMaximum,
                        DefensiveValue = settings.SpecialPortFirepowerPercent
                    },
                    ["(M) Terra"],
                    beacon: "FedSpace, FedLaw Enforced");
                continue;
            }

            var stardockOrdinal = Array.IndexOf(stardockIndexes, index);
            if (stardockOrdinal >= 0)
            {
                var stardockProductivity = OpenTwFormulas.InitialPortProductivityMinimum +
                    OpenTwFormulas.InitialPortProductivityRange - 1;
                var stardockPort = CreatePort(
                    "Stargate Alpha " + ToRomanNumeral(stardockOrdinal + 1),
                    9,
                    "Special",
                    portProductionMaximum,
                    stardockProductivity,
                    stardockProductivity,
                    stardockProductivity);
                stardockPort.FuelOre = stardockPort.FuelOreMaximum;
                stardockPort.Organics = stardockPort.OrganicsMaximum;
                stardockPort.Equipment = stardockPort.EquipmentMaximum;
                stardockPort.DefensiveValue = settings.SpecialPortFirepowerPercent;
                sectors[sectorId] = new Sector(
                    sectorId,
                    "in The Federation",
                    warps,
                    stardockPort,
                    beacon: "FedSpace, FedLaw Enforced");
                continue;
            }

            if (index == rylosIndex || index == alphaCentauriIndex)
            {
                sectors[sectorId] = new Sector(
                    sectorId,
                    "in uncharted space",
                    warps,
                    new PortInfo(
                        index == rylosIndex ? "Rylos" : "Alpha Centauri",
                        0,
                        "Special")
                    {
                        MaximumProduct = portProductionMaximum,
                        DefensiveValue = settings.SpecialPortFirepowerPercent
                    });
                continue;
            }

            generatedPortsBySector.TryGetValue(index, out var port);

            homeworldsBySector.TryGetValue(index, out var homeworlds);
            var planets = homeworlds?
                .Select(homeworld =>
                    $"({ResolveGeneratedPlanetClass(settings, homeworld.PlanetClass, homeworld.PlanetCategoryNumber).ClassCode[0]}) {homeworld.HomeworldName}")
                .ToArray();
            var sector = new Sector(
                sectorId,
                index < settings.ProtectedFedSpaceSectorCount
                    ? "in The Federation"
                    : "in uncharted space",
                warps,
                port,
                planets,
                beacon: index < settings.ProtectedFedSpaceSectorCount
                    ? "FedSpace, FedLaw Enforced"
                    : string.Empty);
            if (homeworlds is not null)
            {
                for (var planetIndex = 0; planetIndex < homeworlds.Count; planetIndex++)
                {
                    var homeworld = homeworlds[planetIndex];
                    var inventory = sector.GetPlanetInventoryAt(planetIndex);
                    inventory.ApplyClassDefinition(
                        ResolveGeneratedPlanetClass(
                            settings,
                            homeworld.PlanetClass,
                            homeworld.PlanetCategoryNumber));
                    inventory.CreatorName = homeworld.RaceName;
                    inventory.AlienHomeworldRaceId = homeworld.RaceId ??
                        homeworld.RaceName.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
                    inventory.OwnerName = homeworld.RaceName;
                    inventory.Ownership = new(PlanetOwnerKind.AlienRace, AlienRaceId: inventory.AlienHomeworldRaceId);
                    homeworld.ToDefinition().ApplyStartingInventory(inventory);
                }
            }

            sectors[sectorId] = sector;
        }

        var maximumCourseLength = settings.MaximumCourseLength == 0
            ? ResolveAutomaticMaximumCourseLength(sectors)
            : settings.MaximumCourseLength;
        return new GeneratedUniverse(
            sectors,
            layout.Bubbles.Count,
            maximumCourseLength);
    }

    private static int NextInitialPortProductivity(DelphiUniverseRandom random)
    {
        return OpenTwFormulas.InitialPortProductivityMinimum +
            random.NextInt(OpenTwFormulas.InitialPortProductivityRange);
    }

    private static int ResolveInitialOrdinaryPortCount(
        int sectorCount,
        int maximumPercent,
        int initialPopulationPercent,
        int fixedPopulationCount)
    {
        var maximum = (int)((long)sectorCount * maximumPercent / 100);
        var active = maximum * initialPopulationPercent / 100;
        return Math.Max(0, active - fixedPopulationCount);
    }

    private static IReadOnlyDictionary<int, PortInfo> PlaceInitialOrdinaryPorts(
        UniverseGenerationSettings settings,
        int ordinaryPortCount,
        DelphiUniverseRandom random,
        IReadOnlyCollection<int> excluded,
        int portProductionMaximum)
    {
        var availableSectorCount = settings.SectorCount - excluded.Distinct().Count();
        if (ordinaryPortCount > availableSectorCount)
        {
            throw new InvalidOperationException(
                "The initial port population exceeds the available sectors.");
        }

        var excludedSet = excluded.ToHashSet();
        var occupied = new HashSet<int>(excludedSet);
        var sectorByOrdinal = new int[ordinaryPortCount];
        for (var ordinal = 0; ordinal < ordinaryPortCount; ordinal++)
        {
            int sectorIndex;
            do
            {
                sectorIndex = random.NextInt(settings.SectorCount);
            }
            while (!occupied.Add(sectorIndex));

            sectorByOrdinal[ordinal] = sectorIndex;
        }

        var classes = BuildClassicInitialPortClasses(ordinaryPortCount);
        var portsBySector = new Dictionary<int, PortInfo>(ordinaryPortCount);
        for (var ordinal = 0; ordinal < ordinaryPortCount; ordinal++)
        {
            var profile = OpenTwFormulas.PortCreationProfiles[classes[ordinal]];
            portsBySector[sectorByOrdinal[ordinal]] = CreatePort(
                OpenTwNameCatalog.GetPortName(settings.Seed, ordinal),
                profile.Class,
                profile.ProductPattern,
                portProductionMaximum,
                NextInitialPortProductivity(random),
                NextInitialPortProductivity(random),
                NextInitialPortProductivity(random),
                NextInitialPortMaximumChange(random, profile.ProductPattern, 0),
                NextInitialPortMaximumChange(random, profile.ProductPattern, 1),
                NextInitialPortMaximumChange(random, profile.ProductPattern, 2));
        }

        return portsBySector;
    }

    private static int[] BuildClassicInitialPortClasses(int ordinaryPortCount)
    {
        if (ordinaryPortCount == 0)
        {
            return [];
        }

        var twentyPercent = ordinaryPortCount * 20 / 100;
        var tenPercent = ordinaryPortCount * 10 / 100;
        var fivePercent = ordinaryPortCount * 5 / 100;
        var classCounts = new[]
        {
            Math.Max(0, twentyPercent - 1),
            twentyPercent,
            twentyPercent,
            tenPercent,
            tenPercent,
            tenPercent,
            fivePercent,
            0
        };
        classCounts[7] = ordinaryPortCount - classCounts.Take(7).Sum();

        var classes = new int[ordinaryPortCount];
        var offset = 0;
        for (var classIndex = 0; classIndex < classCounts.Length; classIndex++)
        {
            Array.Fill(classes, classIndex + 1, offset, classCounts[classIndex]);
            offset += classCounts[classIndex];
        }

        return classes;
    }

    private static int NextInitialPortMaximumChange(
        DelphiUniverseRandom random,
        string productPattern,
        int productIndex)
    {
        var product = (PortProduct)productIndex;
        var portIsSelling = productIndex < productPattern.Length &&
            char.ToUpperInvariant(productPattern[productIndex]) == 'S';
        return OpenTwFormulas.GetPortMaximumChangePercent(
            product,
            portIsSelling,
            random.NextInt(OpenTwFormulas.GetPortMaximumChangeRange(product)));
    }

    private static PortInfo CreatePort(
        string name,
        int portClass,
        string productPattern,
        int portProductionMaximum,
        int fuelOreProductivity,
        int organicsProductivity,
        int equipmentProductivity,
        int fuelOreMaximumChangePercent = 0,
        int organicsMaximumChangePercent = 0,
        int equipmentMaximumChangePercent = 0)
    {
        return new PortInfo(name, portClass, productPattern)
        {
            MaximumProduct = portProductionMaximum,
            FuelOre = fuelOreProductivity * OpenTwFormulas.InitialPortInventoryDays,
            Organics = organicsProductivity * OpenTwFormulas.InitialPortInventoryDays,
            Equipment = equipmentProductivity * OpenTwFormulas.InitialPortInventoryDays,
            FuelOreMaximum = fuelOreProductivity * OpenTwFormulas.PortCapacityDays,
            OrganicsMaximum = organicsProductivity * OpenTwFormulas.PortCapacityDays,
            EquipmentMaximum = equipmentProductivity * OpenTwFormulas.PortCapacityDays,
            FuelOreMaximumChangePercent = fuelOreMaximumChangePercent,
            OrganicsMaximumChangePercent = organicsMaximumChangePercent,
            EquipmentMaximumChangePercent = equipmentMaximumChangePercent
        };
    }

    private static void ApplyFedSpaceWarpRules(
        IReadOnlyList<HashSet<int>> adjacency,
        DelphiUniverseRandom random)
    {
        var fedSpaceCount = Math.Min(RequiredFedSpaceWarps.Length, adjacency.Count);
        var generatedWarpCounts = Enumerable.Range(0, fedSpaceCount)
            .Select(index => adjacency[index].Count)
            .ToArray();
        var generatedOuterWarps = Enumerable.Range(0, fedSpaceCount)
            .Select(index => adjacency[index]
                .Where(destination => destination >= fedSpaceCount)
                .Order()
                .ToArray())
            .ToArray();

        for (var source = 0; source < fedSpaceCount; source++)
        {
            adjacency[source].Clear();
            foreach (var destination in RequiredFedSpaceWarps[source])
            {
                if (destination < fedSpaceCount)
                {
                    adjacency[source].Add(destination);
                }
            }
        }

        var outerCandidates = Enumerable.Range(
            fedSpaceCount,
            adjacency.Count - fedSpaceCount).ToArray();
        for (var source = 0; source < fedSpaceCount; source++)
        {
            var availableSlots = UniverseGenerationSettings.MaximumWarpsPerSector -
                adjacency[source].Count;
            var desiredAdditionalWarps = Math.Min(
                availableSlots,
                Math.Max(0, generatedWarpCounts[source] - adjacency[source].Count));
            if (desiredAdditionalWarps == 0)
            {
                continue;
            }

            random.Shuffle(generatedOuterWarps[source]);
            foreach (var destination in generatedOuterWarps[source])
            {
                if (adjacency[source].Count >=
                    RequiredFedSpaceWarps[source].Length + desiredAdditionalWarps)
                {
                    break;
                }

                adjacency[source].Add(destination);
            }

            random.Shuffle(outerCandidates);
            foreach (var destination in outerCandidates)
            {
                if (adjacency[source].Count >=
                    RequiredFedSpaceWarps[source].Length + desiredAdditionalWarps)
                {
                    break;
                }

                adjacency[source].Add(destination);
            }
        }

        EnsureGeneratedReachability(adjacency, random);
    }

    private static void EnsureGeneratedReachability(
        IReadOnlyList<HashSet<int>> adjacency,
        DelphiUniverseRandom random)
    {
        var reachable = new bool[adjacency.Count];
        var fedSpaceSources = new List<int>();
        var outerSpaceSources = new List<int>();
        var reachableCount = MarkReachableSectors(
            adjacency,
            0,
            reachable,
            fedSpaceSources,
            outerSpaceSources);
        var destinationOrder = Enumerable.Range(0, adjacency.Count).ToArray();
        random.Shuffle(destinationOrder);
        var destinationOffset = 0;

        while (reachableCount < adjacency.Count)
        {
            var sources = outerSpaceSources.Count > 0
                ? outerSpaceSources
                : fedSpaceSources;
            if (sources.Count == 0)
            {
                throw new InvalidOperationException(
                    "The generated universe has no free warp slot to restore reachability.");
            }

            var sourceOffset = random.NextInt(sources.Count);
            var source = sources[sourceOffset];
            while (destinationOffset < destinationOrder.Length &&
                   reachable[destinationOrder[destinationOffset]])
            {
                destinationOffset++;
            }

            if (destinationOffset >= destinationOrder.Length)
            {
                throw new InvalidOperationException(
                    "The generated universe reachability index became inconsistent.");
            }

            var destination = destinationOrder[destinationOffset++];
            adjacency[source].Add(destination);
            if (adjacency[source].Count >= UniverseGenerationSettings.MaximumWarpsPerSector)
            {
                sources[sourceOffset] = sources[^1];
                sources.RemoveAt(sources.Count - 1);
            }

            reachableCount += MarkReachableSectors(
                adjacency,
                destination,
                reachable,
                fedSpaceSources,
                outerSpaceSources);
        }
    }

    private static int MarkReachableSectors(
        IReadOnlyList<HashSet<int>> adjacency,
        int origin,
        bool[] reachable,
        List<int> fedSpaceSources,
        List<int> outerSpaceSources)
    {
        if (reachable[origin])
        {
            return 0;
        }

        var reached = 0;
        var pending = new Queue<int>();
        reachable[origin] = true;
        pending.Enqueue(origin);
        while (pending.TryDequeue(out var sector))
        {
            reached++;
            if (adjacency[sector].Count < UniverseGenerationSettings.MaximumWarpsPerSector)
            {
                (sector < RequiredFedSpaceWarps.Length
                    ? fedSpaceSources
                    : outerSpaceSources).Add(sector);
            }

            foreach (var destination in adjacency[sector])
            {
                if (!reachable[destination])
                {
                    reachable[destination] = true;
                    pending.Enqueue(destination);
                }
            }
        }

        return reached;
    }

    private static int SelectStardockSector(
        IReadOnlyList<HashSet<int>> adjacency,
        Region main,
        int protectedFedSpaceSectorCount,
        DelphiUniverseRandom random)
    {
        var distances = CalculateWarpDistances(adjacency, 0);
        var candidates = Enumerable.Range(main.Start, main.Count)
            .Where(index => index >= protectedFedSpaceSectorCount)
            .ToArray();
        random.Shuffle(candidates);

        bool SeparatedFromFedSpace(int index) =>
            adjacency[index].All(destination => destination >= protectedFedSpaceSectorCount) &&
            !Enumerable.Range(0, protectedFedSpaceSectorCount)
                .Any(source => adjacency[source].Contains(index));

        var preferred = candidates.FirstOrDefault(index =>
            adjacency[index].Count == UniverseGenerationSettings.MaximumWarpsPerSector &&
            distances[index] is >= 2 and <= 10 &&
            SeparatedFromFedSpace(index));
        if (preferred != 0)
        {
            return preferred;
        }

        var separated = candidates
            .Where(index => distances[index] is >= 2 and <= 10 && SeparatedFromFedSpace(index))
            .OrderByDescending(index => adjacency[index].Count)
            .FirstOrDefault();
        if (separated != 0)
        {
            return separated;
        }

        return candidates
            .Where(index => distances[index] >= 0)
            .OrderBy(index => distances[index] > 10 ? distances[index] : 0)
            .ThenByDescending(index => adjacency[index].Count)
            .First();
    }

    private static int[] SelectStardockSectors(
        IReadOnlyList<HashSet<int>> adjacency,
        Region main,
        int count,
        int protectedFedSpaceSectorCount,
        DelphiUniverseRandom random)
    {
        var primary = SelectStardockSector(
            adjacency,
            main,
            protectedFedSpaceSectorCount,
            random);
        if (count == 1)
        {
            return [primary];
        }

        var candidates = Enumerable.Range(main.Start, main.Count)
            .Where(index => index >= protectedFedSpaceSectorCount && index != primary)
            .ToArray();
        if (candidates.Length < count - 1)
        {
            throw new InvalidOperationException(
                "The main universe does not have room for the requested Class 9 ports.");
        }

        random.Shuffle(candidates);
        var deadEnds = candidates
            .Where(index => adjacency[index].Count == 1)
            .ToArray();
        random.Shuffle(deadEnds);

        var selected = new List<int>(count) { primary };
        var selectedSet = new HashSet<int> { primary };
        var minimumDockDistance = CalculateWarpDistances(adjacency, primary);
        for (var ordinal = 1; ordinal < count; ordinal++)
        {
            var anchor = deadEnds
                .Where(index => !selectedSet.Contains(index))
                .OrderByDescending(index => minimumDockDistance[index])
                .FirstOrDefault(-1);
            if (anchor < 0)
            {
                anchor = candidates
                    .Where(index => !selectedSet.Contains(index))
                    .OrderByDescending(index => minimumDockDistance[index])
                    .First();
            }

            var anchorDistances = CalculateWarpDistances(adjacency, anchor);
            var stardock = candidates
                .Where(index => !selectedSet.Contains(index) && anchorDistances[index] >= 0)
                .OrderBy(index => Math.Abs(anchorDistances[index] - 10))
                .ThenByDescending(index => minimumDockDistance[index])
                .ThenByDescending(index => adjacency[index].Count)
                .First();
            selected.Add(stardock);
            selectedSet.Add(stardock);

            var distancesFromStardock = CalculateWarpDistances(adjacency, stardock);
            for (var index = 0; index < minimumDockDistance.Length; index++)
            {
                if (distancesFromStardock[index] >= 0 &&
                    (minimumDockDistance[index] < 0 ||
                     distancesFromStardock[index] < minimumDockDistance[index]))
                {
                    minimumDockDistance[index] = distancesFromStardock[index];
                }
            }
        }

        return selected.ToArray();
    }

    private static string ToRomanNumeral(int value)
    {
        var numerals = new (int Value, string Text)[]
        {
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
            (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
            (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")
        };
        var remaining = value;
        var result = new System.Text.StringBuilder();
        foreach (var numeral in numerals)
        {
            while (remaining >= numeral.Value)
            {
                result.Append(numeral.Text);
                remaining -= numeral.Value;
            }
        }

        return result.ToString();
    }

    private static int[] CalculateWarpDistances(
        IReadOnlyList<HashSet<int>> adjacency,
        int origin)
    {
        var distances = Enumerable.Repeat(-1, adjacency.Count).ToArray();
        var pending = new Queue<int>();
        distances[origin] = 0;
        pending.Enqueue(origin);
        while (pending.TryDequeue(out var sector))
        {
            foreach (var destination in adjacency[sector])
            {
                if (distances[destination] >= 0)
                {
                    continue;
                }

                distances[destination] = distances[sector] + 1;
                pending.Enqueue(destination);
            }
        }

        return distances;
    }

    private static void ApplyStardockAdjacentToTerra(
        IReadOnlyList<HashSet<int>> adjacency,
        int stardock,
        int protectedFedSpaceSectorCount)
    {
        // Indices are zero-based. Sector 7 itself, including every outbound
        // warp, is untouched; 1 -> 2 -> 7 replaces the removed direct approach.
        adjacency[0].Remove(6);
        adjacency[0].Add(stardock);
        if (adjacency[stardock].Contains(9)) return;

        var originalDestinations = adjacency[stardock].Order().ToArray();
        adjacency[stardock].Add(9); // StarDock -> 10 -> 2 -> Terra.
        if (adjacency[stardock].Count <= UniverseGenerationSettings.MaximumWarpsPerSector) return;

        var universe = new Region(0, adjacency.Count);
        foreach (var destination in originalDestinations)
        {
            adjacency[stardock].Remove(destination);
            // The new return route preserves reachability TO Terra. Verify
            // reachability FROM Terra before retiring an old dock exit.
            if (FindReachable(adjacency, 0, universe, reverse: false).Count == adjacency.Count) return;
            adjacency[stardock].Add(destination);
        }

        // Rare bottleneck: every old dock exit is the only entrance to a
        // branch. Give the displaced branch another inbound, never a seventh
        // exit at the dock or a changed outbound at sector 7.
        var displaced = originalDestinations[0];
        adjacency[stardock].Remove(displaced);
        var reachable = FindReachable(adjacency, 0, universe, reverse: false);
        var sources = reachable.Where(source => source is not (0 or 6))
            .OrderBy(source => source == 9 ? -1 : source).ToArray();
        foreach (var source in sources)
        {
            if (adjacency[source].Count < UniverseGenerationSettings.MaximumWarpsPerSector)
            {
                adjacency[source].Add(displaced);
                return;
            }
        }
        foreach (var source in sources)
        {
            var replaceable = adjacency[source].Where(destination =>
                (source >= RequiredFedSpaceWarps.Length || !RequiredFedSpaceWarps[source].Contains(destination)) &&
                !(source == stardock && destination == 9)).Order().ToArray();
            foreach (var destination in replaceable)
            {
                adjacency[source].Remove(destination);
                adjacency[source].Add(displaced);
                if (IsRegionStronglyConnected(adjacency, universe) &&
                    IsRegionStronglyConnected(adjacency, new Region(0, protectedFedSpaceSectorCount))) return;
                adjacency[source].Remove(displaced);
                adjacency[source].Add(destination);
            }
        }
        throw new InvalidOperationException("Cannot connect StarDock to Terra without breaking the six-warp limit or existing routes.");
    }

    private static void EnsureSixWaySector(
        IReadOnlyList<HashSet<int>> adjacency,
        int sector,
        int minimumDestination,
        DelphiUniverseRandom random)
    {
        var destinations = Enumerable.Range(
                minimumDestination,
                Math.Max(0, adjacency.Count - minimumDestination))
            .Where(destination => destination != sector)
            .ToArray();
        random.Shuffle(destinations);
        foreach (var destination in destinations)
        {
            if (adjacency[sector].Count >= UniverseGenerationSettings.MaximumWarpsPerSector)
            {
                return;
            }

            adjacency[sector].Add(destination);
        }

        for (var destination = 0;
             destination < adjacency.Count &&
             adjacency[sector].Count < UniverseGenerationSettings.MaximumWarpsPerSector;
             destination++)
        {
            if (destination != sector)
            {
                adjacency[sector].Add(destination);
            }
        }
    }

    private static PlanetClassDefinition ResolveGeneratedPlanetClass(
        UniverseGenerationSettings settings,
        PlanetClass planetClass,
        int? planetCategoryNumber = null)
    {
        return (planetCategoryNumber is { } categoryNumber
                ? settings.PlanetClasses?.FirstOrDefault(entry => entry.CategoryNumber == categoryNumber)
                : null) ??
            settings.PlanetClasses?.FirstOrDefault(entry => entry.BaseClass == planetClass) ??
            StockPlanetCatalog.Definitions.First(entry => entry.BaseClass == planetClass);
    }

    private static IReadOnlyDictionary<int, List<AlienHomeworldSeed>> PlaceAlienHomeworlds(
        UniverseGenerationSettings settings,
        UniverseLayout layout,
        DelphiUniverseRandom random,
        int maximumPlanetsPerSector,
        IReadOnlyCollection<int> excludedSectors)
    {
        var excluded = excludedSectors.ToHashSet();
        var placements = new Dictionary<int, List<AlienHomeworldSeed>>();
        foreach (var homeworld in GetAlienHomeworldSeeds(settings))
        {
            Region region;
            if (homeworld.RaceName.Equals("Ferrengi", StringComparison.OrdinalIgnoreCase))
            {
                region = settings.FerrengalPlacement.ToUpperInvariant() switch
                {
                    // Classic BIGBANG values select post-main allocation,
                    // main-universe allocation, or any sector outside FedSpace.
                    "YES" when layout.Main.EndExclusive < settings.SectorCount =>
                        new Region(
                            layout.Main.EndExclusive,
                            settings.SectorCount - layout.Main.EndExclusive),
                    "NO" => new Region(
                        settings.ProtectedFedSpaceSectorCount,
                        layout.Main.Count - settings.ProtectedFedSpaceSectorCount),
                    _ => new Region(
                        settings.ProtectedFedSpaceSectorCount,
                        settings.SectorCount - settings.ProtectedFedSpaceSectorCount)
                };
            }
            else
            {
                region = layout.Main;
            }

            var candidates = Enumerable.Range(region.Start, region.Count)
                .Where(index =>
                    !excluded.Contains(index) &&
                    index + 1 >= homeworld.MinimumOuterSector &&
                    (!placements.TryGetValue(index, out var existing) ||
                     existing.Count < maximumPlanetsPerSector))
                .ToArray();
            if (candidates.Length == 0)
            {
                candidates = Enumerable.Range(0, settings.SectorCount)
                    .Where(index =>
                        !excluded.Contains(index) &&
                        (!placements.TryGetValue(index, out var existing) ||
                         existing.Count < maximumPlanetsPerSector))
                    .ToArray();
            }

            if (candidates.Length == 0)
            {
                throw new InvalidOperationException(
                    "The configured universe cannot hold all defined alien homeworlds.");
            }

            random.Shuffle(candidates);
            var sectorIndex = candidates
                .OrderBy(index => placements.TryGetValue(index, out var existing) ? existing.Count : 0)
                .First();
            if (!placements.TryGetValue(sectorIndex, out var sectorHomeworlds))
            {
                sectorHomeworlds = [];
                placements[sectorIndex] = sectorHomeworlds;
            }

            sectorHomeworlds.Add(homeworld);
        }

        return placements;
    }

    private static UniverseLayout BuildRegionLayout(
        UniverseGenerationSettings settings,
        DelphiUniverseRandom random,
        DelphiUniverseRandom bubbleRandom)
    {
        if (settings.BubbleCount == 0)
        {
            return new UniverseLayout(new Region(0, settings.SectorCount), []);
        }

        var minimumMainSectorCount = Math.Max(
            100,
            settings.ProtectedFedSpaceSectorCount + settings.ResolveClassNinePortCount() + 2);
        var plans = new List<BubblePlan>(settings.BubbleCount);
        var reserved = 0;
        for (var index = 0; index < settings.BubbleCount; index++)
        {
            var links = bubbleRandom.NextInclusive(
                settings.MinimumBubbleLinks,
                settings.MaximumBubbleLinks);
            var depths = Enumerable.Range(0, links)
                .Select(_ => bubbleRandom.NextInclusive(
                    settings.MinimumLinkTunnelDepth,
                    settings.MaximumLinkTunnelDepth))
                .ToArray();
            var size = random.NextInclusive(
                settings.MinimumBubbleSize,
                settings.MaximumBubbleSize);
            if (settings.SectorCount - reserved - size - depths.Sum() < minimumMainSectorCount)
            {
                break;
            }

            plans.Add(new BubblePlan(size, depths));
            reserved += size + depths.Sum();
        }

        var mainCount = settings.SectorCount - reserved;
        var bubbleStart = mainCount;
        var tunnelStart = mainCount + plans.Sum(plan => plan.Size);
        var bubbles = new List<BubbleLayout>(plans.Count);
        foreach (var plan in plans)
        {
            var tunnels = new List<Region>(plan.TunnelDepths.Length);
            foreach (var depth in plan.TunnelDepths)
            {
                tunnels.Add(new Region(tunnelStart, depth));
                tunnelStart += depth;
            }

            bubbles.Add(new BubbleLayout(new Region(bubbleStart, plan.Size), tunnels));
            bubbleStart += plan.Size;
        }

        return new UniverseLayout(new Region(0, mainCount), bubbles);
    }

    private static void GenerateRegion(
        IReadOnlyList<HashSet<int>> adjacency,
        Region region,
        UniverseGenerationSettings settings,
        DelphiUniverseRandom random)
    {
        if (region.Count <= 1)
        {
            return;
        }

        AddConnectivityBackbone(adjacency, region, random);
        AddRandomLanes(
            adjacency,
            region,
            (long)region.Count * settings.TwoWayWarpDensityPercent / 100,
            twoWay: true,
            random);
        AddRandomLanes(
            adjacency,
            region,
            (long)region.Count * settings.OneWayWarpDensityPercent / 100,
            twoWay: false,
            random);
    }

    private static void ConnectRegions(
        IReadOnlyList<HashSet<int>> adjacency,
        Region first,
        Region second,
        DelphiUniverseRandom random)
    {
        var firstSector = FindSectorWithCapacity(adjacency, first, random);
        var secondSector = FindSectorWithCapacity(adjacency, second, random);
        AddTwoWayEdge(adjacency, firstSector, secondSector);
    }

    private static void AddConnectivityBackbone(
        IReadOnlyList<HashSet<int>> adjacency,
        Region region,
        DelphiUniverseRandom random)
    {
        var sectorOrder = Enumerable.Range(region.Start, region.Count).ToArray();
        random.Shuffle(sectorOrder);
        for (var index = 1; index < sectorOrder.Length; index++)
        {
            AddTwoWayEdge(adjacency, sectorOrder[index - 1], sectorOrder[index]);
        }
    }

    private static void AddRandomLanes(
        IReadOnlyList<HashSet<int>> adjacency,
        Region region,
        long requested,
        bool twoWay,
        DelphiUniverseRandom random)
    {
        var maximumAttempts = twoWay ? 10_000 : 30_000;
        for (var lane = 0L; lane < requested; lane++)
        {
            for (var attempt = 0; attempt < maximumAttempts; attempt++)
            {
                var source = region.Start + random.NextInt(region.Count);
                var destination = region.Start + random.NextInt(region.Count);
                if (source == destination ||
                    adjacency[source].Count >= UniverseGenerationSettings.MaximumWarpsPerSector ||
                    adjacency[source].Contains(destination) ||
                    (twoWay &&
                     adjacency[destination].Count >= UniverseGenerationSettings.MaximumWarpsPerSector))
                {
                    continue;
                }

                adjacency[source].Add(destination);
                if (twoWay)
                {
                    adjacency[destination].Add(source);
                }

                break;
            }
        }
    }

    private static void EnsureEverySectorHasOutboundWarp(
        IReadOnlyList<HashSet<int>> adjacency,
        Region region,
        DelphiUniverseRandom random)
    {
        for (var source = region.Start; source < region.EndExclusive; source++)
        {
            if (adjacency[source].Count > 0)
            {
                continue;
            }

            var destination = FindSectorWithCapacity(
                adjacency,
                region,
                random,
                excludedSector: source);
            AddTwoWayEdge(adjacency, source, destination);
        }
    }

    private static void RepairDisconnectedSectors(
        IReadOnlyList<HashSet<int>> adjacency,
        Region region,
        DelphiUniverseRandom random,
        bool preserveRequiredFedSpaceWarps = false)
    {
        var anchor = region.Start;
        while (true)
        {
            var forward = FindReachable(adjacency, anchor, region, reverse: false);
            var reverse = FindReachable(adjacency, anchor, region, reverse: true);
            var disconnected = Enumerable.Range(region.Start, region.Count)
                .FirstOrDefault(
                    sector => !forward.Contains(sector) || !reverse.Contains(sector),
                    -1);
            if (disconnected < 0)
            {
                if (forward.Count == region.Count && reverse.Count == region.Count)
                {
                    return;
                }

                throw new InvalidOperationException(
                    "The generated region has no free warp slots for connectivity repair.");
            }

            var connectedCandidates = forward
                .Where(reverse.Contains)
                .Where(sector => sector != disconnected)
                .ToArray();
            if (connectedCandidates.Length == 0)
            {
                throw new InvalidOperationException(
                    "The generated region has no free warp slots for connectivity repair.");
            }

            var candidatesWithCapacity = connectedCandidates
                .Where(sector =>
                    adjacency[sector].Count < UniverseGenerationSettings.MaximumWarpsPerSector)
                .ToArray();
            var destinationCandidates = candidatesWithCapacity.Length > 0
                ? candidatesWithCapacity
                : connectedCandidates;
            var destination = destinationCandidates[random.NextInt(destinationCandidates.Length)];
            AddRepairEdge(
                adjacency,
                disconnected,
                destination,
                random,
                preserveRequiredFedSpaceWarps);
            AddRepairEdge(
                adjacency,
                destination,
                disconnected,
                random,
                preserveRequiredFedSpaceWarps);
        }
    }

    private static void RepairExpandedFedSpaceConnectivity(
        IReadOnlyList<HashSet<int>> adjacency,
        int protectedFedSpaceSectorCount,
        DelphiUniverseRandom random)
    {
        var protectedRegion = new Region(0, protectedFedSpaceSectorCount);
        var universeRegion = new Region(0, adjacency.Count);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            RepairDisconnectedSectors(
                adjacency,
                protectedRegion,
                random,
                preserveRequiredFedSpaceWarps: true);
            RepairDisconnectedSectors(
                adjacency,
                universeRegion,
                random,
                preserveRequiredFedSpaceWarps: true);
            if (IsRegionStronglyConnected(adjacency, protectedRegion))
            {
                return;
            }
        }

        throw new InvalidOperationException(
            "The expanded protected FedSpace zone could not be connected without violating " +
            "the six-warp sector limit.");
    }

    private static bool IsRegionStronglyConnected(
        IReadOnlyList<HashSet<int>> adjacency,
        Region region)
    {
        return FindReachable(adjacency, region.Start, region, reverse: false).Count == region.Count &&
            FindReachable(adjacency, region.Start, region, reverse: true).Count == region.Count;
    }

    private static void AddRepairEdge(
        IReadOnlyList<HashSet<int>> adjacency,
        int source,
        int destination,
        DelphiUniverseRandom random,
        bool preserveRequiredFedSpaceWarps)
    {
        if (adjacency[source].Contains(destination))
        {
            return;
        }

        if (adjacency[source].Count >= UniverseGenerationSettings.MaximumWarpsPerSector)
        {
            var replaceable = adjacency[source]
                .Where(existing =>
                    !preserveRequiredFedSpaceWarps ||
                    source >= RequiredFedSpaceWarps.Length ||
                    !RequiredFedSpaceWarps[source].Contains(existing))
                .ToArray();
            if (replaceable.Length == 0)
            {
                throw new InvalidOperationException(
                    "The generated region has no replaceable warp slot for connectivity repair.");
            }

            adjacency[source].Remove(replaceable[random.NextInt(replaceable.Length)]);
        }

        adjacency[source].Add(destination);
    }

    private static HashSet<int> FindReachable(
        IReadOnlyList<HashSet<int>> adjacency,
        int start,
        Region region,
        bool reverse)
    {
        IReadOnlyList<List<int>>? reverseAdjacency = null;
        if (reverse)
        {
            var reverseLists = Enumerable.Range(0, region.Count)
                .Select(_ => new List<int>())
                .ToArray();
            for (var source = region.Start; source < region.EndExclusive; source++)
            {
                foreach (var destination in adjacency[source])
                {
                    if (destination >= region.Start && destination < region.EndExclusive)
                    {
                        reverseLists[destination - region.Start].Add(source);
                    }
                }
            }

            reverseAdjacency = reverseLists;
        }

        var visited = new HashSet<int> { start };
        var pending = new Queue<int>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var source))
        {
            IEnumerable<int> destinations = reverse
                ? reverseAdjacency![source - region.Start]
                : adjacency[source];
            foreach (var destination in destinations)
            {
                if (destination >= region.Start &&
                    destination < region.EndExclusive &&
                    visited.Add(destination))
                {
                    pending.Enqueue(destination);
                }
            }
        }

        return visited;
    }

    private static void ConnectBubbles(
        IReadOnlyList<HashSet<int>> adjacency,
        UniverseLayout layout,
        int protectedFedSpaceSectorCount,
        DelphiUniverseRandom random)
    {
        foreach (var bubble in layout.Bubbles)
        {
            foreach (var tunnel in bubble.Tunnels)
            {
                var mainSector = FindSectorWithCapacity(
                    adjacency,
                    layout.Main,
                    random,
                    minimumOffset: protectedFedSpaceSectorCount);
                var bubbleSector = FindSectorWithCapacity(adjacency, bubble.Region, random);
                var previous = mainSector;
                for (var offset = 0; offset < tunnel.Count; offset++)
                {
                    var current = tunnel.Start + offset;
                    AddTwoWayEdge(adjacency, previous, current);
                    previous = current;
                }

                AddTwoWayEdge(adjacency, previous, bubbleSector);
            }
        }
    }

    private static int FindSectorWithCapacity(
        IReadOnlyList<HashSet<int>> adjacency,
        Region region,
        DelphiUniverseRandom random,
        int minimumOffset = 0,
        int excludedSector = -1)
    {
        var usableStart = region.Start + Math.Min(minimumOffset, region.Count - 1);
        var usableCount = region.EndExclusive - usableStart;
        for (var attempt = 0; attempt < usableCount * 2; attempt++)
        {
            var candidate = usableStart + random.NextInt(usableCount);
            if (candidate != excludedSector &&
                adjacency[candidate].Count < UniverseGenerationSettings.MaximumWarpsPerSector)
            {
                return candidate;
            }
        }

        for (var candidate = usableStart; candidate < region.EndExclusive; candidate++)
        {
            if (candidate != excludedSector &&
                adjacency[candidate].Count < UniverseGenerationSettings.MaximumWarpsPerSector)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("The generated region has no free warp slot for a bubble link.");
    }

    private static void AddTwoWayEdge(
        IReadOnlyList<HashSet<int>> adjacency,
        int source,
        int destination)
    {
        if (source == destination)
        {
            return;
        }

        if ((!adjacency[source].Contains(destination) &&
             adjacency[source].Count >= UniverseGenerationSettings.MaximumWarpsPerSector) ||
            (!adjacency[destination].Contains(source) &&
             adjacency[destination].Count >= UniverseGenerationSettings.MaximumWarpsPerSector))
        {
            throw new InvalidOperationException("A generated sector exceeded the six-warp OpenTW limit.");
        }

        adjacency[source].Add(destination);
        adjacency[destination].Add(source);
    }

    private static int ResolveAutomaticMaximumCourseLength(
        IReadOnlyDictionary<long, Sector> sectors)
    {
        var sectorIds = sectors.Keys.Order().ToArray();
        var indexBySectorId = sectorIds
            .Select((sectorId, index) => (sectorId, index))
            .ToDictionary(pair => pair.sectorId, pair => pair.index);
        var adjacency = sectorIds
            .Select(sectorId => sectors[sectorId].Warps
                .Where(indexBySectorId.ContainsKey)
                .Select(destination => indexBySectorId[destination])
                .ToArray())
            .ToArray();
        var origins = sectorIds.Length <= 30_000
            ? Enumerable.Range(0, sectorIds.Length).ToArray()
            : SelectDiameterLandmarks(sectorIds.Length);
        var distances = new int[sectorIds.Length];
        var pending = new int[sectorIds.Length];
        var maximum = 0;

        foreach (var origin in origins)
        {
            Array.Fill(distances, -1);
            distances[origin] = 0;
            var head = 0;
            var tail = 0;
            pending[tail++] = origin;
            while (head < tail)
            {
                var source = pending[head++];
                var nextDistance = distances[source] + 1;
                foreach (var destination in adjacency[source])
                {
                    if (distances[destination] >= 0)
                    {
                        continue;
                    }

                    distances[destination] = nextDistance;
                    maximum = Math.Max(maximum, nextDistance);
                    if (maximum >= byte.MaxValue)
                    {
                        return byte.MaxValue;
                    }

                    pending[tail++] = destination;
                }
            }
        }

        return Math.Max(20, maximum);
    }

    private static int[] SelectDiameterLandmarks(int sectorCount)
    {
        const int maximumLandmarks = 256;
        var stride = Math.Max(1, sectorCount / maximumLandmarks);
        return Enumerable.Range(0, maximumLandmarks)
            .Select(index => Math.Min(sectorCount - 1, index * stride))
            .Distinct()
            .ToArray();
    }

    private sealed class DelphiUniverseRandom(int seed)
    {
        private uint _state = unchecked((uint)seed);

        public int NextInt(int maximumExclusive)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumExclusive);
            _state = unchecked(_state * 0x08088405U + 1U);
            return (int)(((ulong)_state * (uint)maximumExclusive) >> 32);
        }

        public int NextInclusive(int minimum, int maximum)
        {
            if (maximum < minimum)
            {
                throw new ArgumentOutOfRangeException(nameof(maximum));
            }

            return minimum + NextInt(maximum - minimum + 1);
        }

        public void Shuffle<T>(T[] values)
        {
            for (var index = values.Length - 1; index > 0; index--)
            {
                var replacement = NextInt(index + 1);
                (values[index], values[replacement]) = (values[replacement], values[index]);
            }
        }
    }

    private readonly record struct Region(int Start, int Count)
    {
        public int EndExclusive => Start + Count;
    }

    private sealed record BubblePlan(int Size, int[] TunnelDepths);
    private sealed record BubbleLayout(Region Region, IReadOnlyList<Region> Tunnels);
    private sealed record UniverseLayout(Region Main, IReadOnlyList<BubbleLayout> Bubbles);
    private sealed record GeneratedUniverse(
        IReadOnlyDictionary<long, Sector> Sectors,
        int ActualBubbleCount,
        int MaximumCourseLength);
}
