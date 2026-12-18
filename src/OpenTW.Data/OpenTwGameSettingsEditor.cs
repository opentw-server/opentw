using OpenTW.Core;

namespace OpenTW.Data;

public static class OpenTwGameSettingsEditor
{
    public static OpenTwGame Update(
        OpenTwGame existing,
        string? name,
        GameplayRuleSettings gameplayRules,
        TimeProvider? timeProvider = null)
    {
        return Update(
            existing,
            name,
            existing.GenerationSettings,
            gameplayRules,
            existing.RefitPrices,
            timeProvider);
    }

    public static OpenTwGame Update(
        OpenTwGame existing,
        string? name,
        UniverseGenerationSettings? generationSettings,
        GameplayRuleSettings gameplayRules,
        TimeProvider? timeProvider = null)
    {
        return Update(
            existing,
            name,
            generationSettings,
            gameplayRules,
            existing.RefitPrices,
            timeProvider);
    }

    public static OpenTwGame Update(
        OpenTwGame existing,
        string? name,
        UniverseGenerationSettings? generationSettings,
        GameplayRuleSettings gameplayRules,
        RefitPriceSettings refitPrices,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(gameplayRules);
        ArgumentNullException.ThrowIfNull(refitPrices);
        generationSettings?.Validate();
        refitPrices.Validate();
        var updatedRules = gameplayRules.UpgradeToCurrent();
        var updatedName = string.IsNullOrWhiteSpace(name)
            ? existing.Name
            : name.Trim();
        if (updatedName == existing.Name &&
            generationSettings == existing.GenerationSettings &&
            updatedRules == existing.GameplayRules &&
            refitPrices == existing.RefitPrices)
        {
            return existing;
        }

        var clock = timeProvider ?? TimeProvider.System;
        var transitionedAtUtc = clock.GetUtcNow();
        var snapshot = existing.CaptureSnapshot();
        if (existing.GameplayRules.HighScoreUpdateMode != updatedRules.HighScoreUpdateMode ||
            existing.GameplayRules.HighScoreDisplayType != updatedRules.HighScoreDisplayType)
        {
            snapshot = snapshot with
            {
                CachedHighScoreReport = null,
                CachedHighScoreAtUtc = default
            };
        }
        if (existing.GameplayRules.RankingsUpdateMode != updatedRules.RankingsUpdateMode ||
            existing.GameplayRules.RankingsDisplayType != updatedRules.RankingsDisplayType)
        {
            snapshot = snapshot with
            {
                CachedRankingsReport = null,
                CachedRankingsAtUtc = default,
                CachedRankingsShowValues = false
            };
        }
        if (TurnPolicyChanged(existing.GameplayRules, updatedRules))
        {
            ApplyTurnPolicyTransition(
                snapshot.Players,
                existing.GameplayRules,
                updatedRules,
                transitionedAtUtc);
        }

        var sectors = existing.GameplayRules.PortProductionMaximum ==
            updatedRules.PortProductionMaximum
                ? snapshot.Sectors
                : ApplyPortProductionMaximumTransition(
                    snapshot.Sectors,
                    updatedRules.PortProductionMaximum);

        IReadOnlyList<PlanetClassDefinition>? activePlanetClasses =
            generationSettings?.PlanetClasses ?? snapshot.ActivePlanetClasses;
        IReadOnlyList<ShipClassDefinition>? activeShipClasses =
            generationSettings?.ShipClasses ?? snapshot.ActiveShipClasses;
        IReadOnlyList<AlienRaceDefinition>? activeAlienRaces = snapshot.ActiveAlienRaces;
        if (generationSettings?.AlienRaces is { Count: > 0 } configuredAlienRaces &&
            activeAlienRaces is { Count: > 0 })
        {
            activeAlienRaces = activeAlienRaces
                .Select(active =>
                {
                    var configured = configuredAlienRaces.FirstOrDefault(candidate =>
                        candidate.RaceId.Equals(active.RaceId, StringComparison.OrdinalIgnoreCase));
                    return configured is null
                        ? active
                        : active with
                        {
                            ActionLatencyMilliseconds = configured.ActionLatencyMilliseconds
                        };
                })
                .ToArray();
        }
        if (generationSettings?.PlanetClasses is { Count: > 0 } revisedPlanetClasses &&
            !PlanetCatalogsEqual(existing.ActivePlanetClasses, revisedPlanetClasses))
        {
            foreach (OpenTwPlanetSnapshot planet in snapshot.Sectors.SelectMany(sector => sector.Planets))
            {
                if (planet.Inventory.PlanetCategoryNumber is not { } category)
                    continue;
                PlanetClassDefinition? definition = revisedPlanetClasses.FirstOrDefault(candidate =>
                    candidate.CategoryNumber == category);
                if (definition is not null)
                    planet.Inventory.ApplyClassDefinition(definition);
            }
        }

        return OpenTwGame.RestoreSnapshot(
            snapshot with
            {
                CapturedAtUtc = transitionedAtUtc,
                Name = updatedName,
                Sectors = sectors,
                TerraColonists = Math.Min(
                    snapshot.TerraColonists,
                    updatedRules.MaximumTerraColonists),
                TerraColonistRegenerationRemainder =
                    existing.GameplayRules.TerraColonistRegenerationMode ==
                        updatedRules.TerraColonistRegenerationMode &&
                    existing.GameplayRules.TerraColonistRegenerationRate ==
                        updatedRules.TerraColonistRegenerationRate
                        ? snapshot.TerraColonistRegenerationRemainder
                        : 0,
                GenerationSettings = generationSettings,
                GameplayRules = updatedRules,
                RefitPrices = refitPrices,
                ActiveAlienRaces = activeAlienRaces,
                ActiveShipClasses = activeShipClasses,
                ActivePlanetClasses = activePlanetClasses
            },
            clock);
    }

    private static IReadOnlyList<OpenTwSectorSnapshot> ApplyPortProductionMaximumTransition(
        IReadOnlyList<OpenTwSectorSnapshot> sectors,
        int updatedMaximum)
    {
        return sectors
            .Select(sector => sector.Port is not { } port
                ? sector
                : sector with
                {
                    Port = port with
                    {
                        MaximumProduct = updatedMaximum,
                        FuelOreMaximum = Math.Min(port.FuelOreMaximum, updatedMaximum),
                        OrganicsMaximum = Math.Min(port.OrganicsMaximum, updatedMaximum),
                        EquipmentMaximum = Math.Min(port.EquipmentMaximum, updatedMaximum),
                        FuelOre = Math.Min(
                            port.FuelOre,
                            Math.Min(port.FuelOreMaximum, updatedMaximum)),
                        Organics = Math.Min(
                            port.Organics,
                            Math.Min(port.OrganicsMaximum, updatedMaximum)),
                        Equipment = Math.Min(
                            port.Equipment,
                            Math.Min(port.EquipmentMaximum, updatedMaximum))
                    }
                })
            .ToArray();
    }

    private static bool PlanetCatalogsEqual(
        IReadOnlyList<PlanetClassDefinition> left,
        IReadOnlyList<PlanetClassDefinition> right)
    {
        if (left.Count != right.Count)
            return false;

        return left.Zip(right).All(pair =>
            pair.First.Key.Equals(pair.Second.Key, StringComparison.OrdinalIgnoreCase) &&
            pair.First.CategoryNumber == pair.Second.CategoryNumber &&
            pair.First.BaseClass == pair.Second.BaseClass &&
            pair.First.ClassCode == pair.Second.ClassCode &&
            pair.First.Name == pair.Second.Name &&
            pair.First.Description == pair.Second.Description &&
            pair.First.MaximumFuelOre == pair.Second.MaximumFuelOre &&
            pair.First.MaximumOrganics == pair.Second.MaximumOrganics &&
            pair.First.MaximumEquipment == pair.Second.MaximumEquipment &&
            pair.First.MaximumFuelOreColonists == pair.Second.MaximumFuelOreColonists &&
            pair.First.MaximumOrganicsColonists == pair.Second.MaximumOrganicsColonists &&
            pair.First.MaximumEquipmentColonists == pair.Second.MaximumEquipmentColonists &&
            pair.First.StartingFuelOre == pair.Second.StartingFuelOre &&
            pair.First.StartingOrganics == pair.Second.StartingOrganics &&
            pair.First.StartingEquipment == pair.Second.StartingEquipment &&
            pair.First.RestrictedStartingProducts == pair.Second.RestrictedStartingProducts &&
            pair.First.HazardLevel == pair.Second.HazardLevel &&
            pair.First.HabitabilityRating == pair.Second.HabitabilityRating &&
            pair.First.FuelOreProductionRatio == pair.Second.FuelOreProductionRatio &&
            pair.First.OrganicsProductionRatio == pair.Second.OrganicsProductionRatio &&
            pair.First.EquipmentProductionRatio == pair.Second.EquipmentProductionRatio &&
            pair.First.FighterProductionRatio == pair.Second.FighterProductionRatio &&
            pair.First.TreasuryDailyInterestPercent == pair.Second.TreasuryDailyInterestPercent &&
            pair.First.CitadelUpgradeDays.SequenceEqual(pair.Second.CitadelUpgradeDays) &&
            OptionalSequenceEqual(pair.First.CitadelUpgradeColonists, pair.Second.CitadelUpgradeColonists) &&
            OptionalSequenceEqual(pair.First.CitadelUpgradeFuelOre, pair.Second.CitadelUpgradeFuelOre) &&
            OptionalSequenceEqual(pair.First.CitadelUpgradeOrganics, pair.Second.CitadelUpgradeOrganics) &&
            OptionalSequenceEqual(pair.First.CitadelUpgradeEquipment, pair.Second.CitadelUpgradeEquipment) &&
            pair.First.MaximumFighters == pair.Second.MaximumFighters &&
            pair.First.MaximumShields == pair.Second.MaximumShields &&
            pair.First.General == pair.Second.General &&
            pair.First.Maker == pair.Second.Maker);
    }

    private static bool OptionalSequenceEqual<T>(IReadOnlyList<T>? left, IReadOnlyList<T>? right)
    {
        return left is null ? right is null : right is not null && left.SequenceEqual(right);
    }

    private static bool TurnPolicyChanged(
        GameplayRuleSettings previous,
        GameplayRuleSettings updated)
    {
        return
            previous.TurnsPerDay != updated.TurnsPerDay ||
            previous.TurnAccumulationDays != updated.TurnAccumulationDays ||
            previous.UnlimitedTurns != updated.UnlimitedTurns;
    }

    private static void ApplyTurnPolicyTransition(
        IEnumerable<PlayerState> players,
        GameplayRuleSettings previous,
        GameplayRuleSettings updated,
        DateTimeOffset transitionedAtUtc)
    {
        foreach (var player in players.Where(player => !player.IsAlien))
        {
            if (updated.UnlimitedTurns)
            {
                player.Turns = -1;
            }
            else if (previous.UnlimitedTurns || player.Turns < 0)
            {
                player.Turns = updated.TurnsPerDay;
            }
            else
            {
                player.Turns = Math.Min(player.Turns, updated.MaximumBankedTurns);
            }

            player.LastTurnAccrualAtUtc = transitionedAtUtc;
        }
    }
}
