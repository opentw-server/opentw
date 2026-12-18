namespace OpenTW.Core;

public sealed record UniverseValidationIssue(string Code, string Message);

public sealed record UniverseValidationResult(
    bool IsValid,
    IReadOnlyList<UniverseValidationIssue> Issues);

public static class UniverseValidator
{
    public static UniverseValidationResult Validate(OpenTwGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var snapshot = game.CaptureSnapshot();
        var issues = new List<UniverseValidationIssue>();
        var sectors = snapshot.Sectors.ToDictionary(sector => sector.Id);

        if (sectors.Count == 0)
        {
            AddIssue(issues, "universe.empty", "Universe contains no sectors.");
            return new UniverseValidationResult(false, issues);
        }

        if (snapshot.GenerationSettings is not null &&
            snapshot.GenerationSettings.SectorCount != sectors.Count)
        {
            AddIssue(
                issues,
                "generation.sector_count",
                $"Generation metadata expects {snapshot.GenerationSettings.SectorCount:N0} sectors, " +
                $"but the universe contains {sectors.Count:N0}.");
        }

        foreach (var sector in sectors.Values.OrderBy(sector => sector.Id))
        {
            if (sector.Id <= 0)
            {
                AddIssue(
                    issues,
                    "sector.id",
                    $"Sector id {sector.Id} must be positive.");
            }

            if (sector.Warps.Count > UniverseGenerationSettings.MaximumWarpsPerSector)
            {
                AddIssue(
                    issues,
                    "warp.maximum",
                    $"Sector {sector.Id} has {sector.Warps.Count} warps; maximum is " +
                    $"{UniverseGenerationSettings.MaximumWarpsPerSector}.");
            }

            if (sector.Warps.Count != sector.Warps.Distinct().Count())
            {
                AddIssue(
                    issues,
                    "warp.duplicate",
                    $"Sector {sector.Id} contains duplicate warp destinations.");
            }

            foreach (var warp in sector.Warps)
            {
                if (warp == sector.Id)
                {
                    AddIssue(
                        issues,
                        "warp.self",
                        $"Sector {sector.Id} contains a self-referencing warp.");
                }
                else if (!sectors.ContainsKey(warp))
                {
                    AddIssue(
                        issues,
                        "warp.missing_destination",
                        $"Sector {sector.Id} warps to missing sector {warp}.");
                }
            }

            if (sector.Port is not null && sector.Port.Class is < 0 or > 9)
            {
                AddIssue(
                    issues,
                    "port.class",
                    $"Sector {sector.Id} has unsupported port class {sector.Port.Class}.");
            }
        }

        ValidateReachability(sectors, issues);
        ValidateSpecialSectors(sectors, issues);
        ValidatePlanetRegistries(sectors, issues);

        return new UniverseValidationResult(issues.Count == 0, issues);
    }

    private static void ValidateReachability(
        IReadOnlyDictionary<long, OpenTwSectorSnapshot> sectors,
        ICollection<UniverseValidationIssue> issues)
    {
        var start = sectors.ContainsKey(1) ? 1 : sectors.Keys.Min();
        var visited = new HashSet<long> { start };
        var pending = new Queue<long>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var sectorId))
        {
            foreach (var destination in sectors[sectorId].Warps)
            {
                if (sectors.ContainsKey(destination) && visited.Add(destination))
                {
                    pending.Enqueue(destination);
                }
            }
        }

        if (visited.Count != sectors.Count)
        {
            AddIssue(
                issues,
                "universe.unreachable",
                $"{sectors.Count - visited.Count:N0} sector(s) cannot be reached from sector {start}.");
        }
    }

    private static void ValidateSpecialSectors(
        IReadOnlyDictionary<long, OpenTwSectorSnapshot> sectors,
        ICollection<UniverseValidationIssue> issues)
    {
        if (!sectors.TryGetValue(1, out var sol) ||
            sol.Port?.Class != 0 ||
            !sol.Planets.Any(planet =>
                NormalizePlanetName(planet.Name).Equals("Terra", StringComparison.OrdinalIgnoreCase)))
        {
            AddIssue(
                issues,
                "special.sol",
                "Sector 1 must contain the class 0 Sol port and Terra.");
        }

        var stardocks = sectors.Values.Count(sector => sector.Port?.Class == 9);
        if (stardocks < 1)
        {
            AddIssue(
                issues,
                "special.stardock",
                "Universe must contain at least one class 9 StarDock.");
        }
    }

    private static void ValidatePlanetRegistries(
        IReadOnlyDictionary<long, OpenTwSectorSnapshot> sectors,
        ICollection<UniverseValidationIssue> issues)
    {
        var registryNumbers = new HashSet<long>();
        foreach (var sector in sectors.Values)
        {
            foreach (var planet in sector.Planets)
            {
                var registryNumber = planet.Inventory.RegistryNumber;
                if (registryNumber <= 0)
                {
                    AddIssue(
                        issues,
                        "planet.registry",
                        $"Planet '{planet.Name}' in sector {sector.Id} has no positive registry number.");
                }
                else if (!registryNumbers.Add(registryNumber))
                {
                    AddIssue(
                        issues,
                        "planet.registry_duplicate",
                        $"Planet registry number {registryNumber} is duplicated.");
                }
            }
        }
    }

    private static string NormalizePlanetName(string planetName)
    {
        return planetName
            .Replace("(M)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(C)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(G)", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }

    private static void AddIssue(
        ICollection<UniverseValidationIssue> issues,
        string code,
        string message)
    {
        issues.Add(new UniverseValidationIssue(code, message));
    }
}
