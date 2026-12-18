namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    public const long MaximumPlanetaryTreasuryCredits = 999_999_999_999_999;
    private const int MaximumPlanetaryProductionCatchUpDays = 40;

    private readonly TimeProvider _timeProvider;
    private readonly int _stellarYearOffset;
    private readonly object _economyLock = new();
    private readonly object _planetaryEconomyLock = new();
    private readonly object _portEconomyLock = new();
    private long _terraColonists;
    private DateTimeOffset _terraColonistsUpdatedAtUtc;
    private long _terraColonistRegenerationRemainder;
    private DateTimeOffset _planetaryEconomyUpdatedAtUtc;
    private DateTimeOffset _nextBackgroundPlanetaryEconomySweepAtUtc;
    private DateTimeOffset _portEconomyUpdatedAtUtc;

    public long TerraColonists
    {
        get
        {
            lock (_executionGate)
            {
                lock (_economyLock)
                {
                    AdvanceTerraColonistsLocked();
                    return _terraColonists;
                }
            }
        }
    }

    private void InitializeEconomy()
    {
        var now = _timeProvider.GetUtcNow();
        _terraColonists = _gameplayRules.MaximumTerraColonists;
        _terraColonistsUpdatedAtUtc = now;
        _planetaryEconomyUpdatedAtUtc = now;
        _nextBackgroundPlanetaryEconomySweepAtUtc = now;
        _portEconomyUpdatedAtUtc = now;

        foreach (var port in _sectors.Values
                     .Select(sector => sector.Port)
                     .Where(port => port is not null)
                     .Cast<PortInfo>())
        {
            if (port.LastRegenerationAtUtc == default)
            {
                port.LastRegenerationAtUtc = now;
            }

            if (port.LastReportAtUtc == default)
            {
                port.ReportFuelOre = port.FuelOre;
                port.ReportOrganics = port.Organics;
                port.ReportEquipment = port.Equipment;
                port.LastReportAtUtc = now;
            }
        }

        foreach (var inventory in _sectors.Values.SelectMany(GetPlanetInventories))
        {
            if (inventory.TreasuryInterestUpdatedAtUtc == default)
            {
                inventory.TreasuryInterestUpdatedAtUtc = now;
            }

            if (inventory.ProductionUpdatedAtUtc == default)
            {
                inventory.ProductionUpdatedAtUtc = now;
            }
        }
    }

    private int GetTerraTakeMaximum(PlayerState player)
    {
        return GetEmptyCargoHolds(player);
    }

    private bool TryTakeTerraColonists(int requested)
    {
        lock (_economyLock)
        {
            AdvanceTerraColonistsLocked();
            if (requested < 0 || requested > _terraColonists)
            {
                return false;
            }

            _terraColonists -= requested;
            return true;
        }
    }

    private bool TryReturnTerraColonists(int quantity)
    {
        if (quantity <= 0)
        {
            return false;
        }

        lock (_economyLock)
        {
            AdvanceTerraColonistsLocked();
            if (quantity > _gameplayRules.MaximumTerraColonists - _terraColonists)
            {
                return false;
            }

            _terraColonists += quantity;
            return true;
        }
    }

    private TerraEconomyState CaptureTerraEconomyState()
    {
        lock (_economyLock)
        {
            AdvanceTerraColonistsLocked();
            return new TerraEconomyState(
                _terraColonists,
                _terraColonistsUpdatedAtUtc,
                _terraColonistRegenerationRemainder);
        }
    }

    private void RestoreTerraEconomyState(
        int snapshotSchemaVersion,
        long colonists,
        DateTimeOffset updatedAtUtc,
        long regenerationRemainder)
    {
        lock (_economyLock)
        {
            var now = _timeProvider.GetUtcNow();
            if (snapshotSchemaVersion < 2)
            {
                _terraColonists = _gameplayRules.MaximumTerraColonists;
                _terraColonistsUpdatedAtUtc = now;
                _terraColonistRegenerationRemainder = 0;
                return;
            }

            if (colonists < 0)
            {
                throw new InvalidDataException("OpenTW snapshot contains a negative Terra colonist count.");
            }

            if (regenerationRemainder < 0 ||
                regenerationRemainder >= TimeSpan.TicksPerDay)
            {
                throw new InvalidDataException("OpenTW snapshot contains an invalid Terra regeneration remainder.");
            }

            _terraColonists = Math.Min(colonists, _gameplayRules.MaximumTerraColonists);
            _terraColonistsUpdatedAtUtc =
                updatedAtUtc == default || updatedAtUtc > now ? now : updatedAtUtc;
            _terraColonistRegenerationRemainder = regenerationRemainder;
            AdvanceTerraColonistsLocked();
        }
    }

    private void AdvanceTerraColonistsLocked()
    {
        var now = _timeProvider.GetUtcNow();
        if (now <= _terraColonistsUpdatedAtUtc)
        {
            return;
        }

        var elapsedTicks = (now - _terraColonistsUpdatedAtUtc).Ticks;
        var productionNumerator =
            (decimal)elapsedTicks * _gameplayRules.TerraColonistRegenerationPerDay +
            _terraColonistRegenerationRemainder;
        var generated = decimal.Floor(productionNumerator / TimeSpan.TicksPerDay);
        var nextCount = (decimal)_terraColonists + generated;

        _terraColonists = nextCount >= _gameplayRules.MaximumTerraColonists
            ? _gameplayRules.MaximumTerraColonists
            : decimal.ToInt64(nextCount);
        _terraColonistRegenerationRemainder =
            decimal.ToInt64(productionNumerator % TimeSpan.TicksPerDay);
        _terraColonistsUpdatedAtUtc = now;
    }

    private DateTimeOffset CapturePlanetaryEconomyState()
    {
        lock (_planetaryEconomyLock)
        {
            AdvancePlanetaryEconomyLocked();
            return _planetaryEconomyUpdatedAtUtc;
        }
    }

    private void RestorePlanetaryEconomyState(
        int snapshotSchemaVersion,
        DateTimeOffset updatedAtUtc)
    {
        lock (_planetaryEconomyLock)
        {
            var now = _timeProvider.GetUtcNow();
            if (snapshotSchemaVersion < 3 || updatedAtUtc == default)
            {
                _planetaryEconomyUpdatedAtUtc = now;
                return;
            }

            _planetaryEconomyUpdatedAtUtc = updatedAtUtc > now ? now : updatedAtUtc;
            foreach (var inventory in _planetSectorIds
                         .Select(sectorId => _sectors[sectorId])
                         .SelectMany(GetPlanetInventories))
            {
                RestorePlanetProductionState(
                    inventory,
                    snapshotSchemaVersion,
                    now);
            }
            AdvancePlanetaryEconomyLocked();
        }
    }

    private void AdvancePlanetaryEconomy(bool force = true)
    {
        lock (_planetaryEconomyLock)
        {
            var now = _timeProvider.GetUtcNow();
            if (!force && now < _nextBackgroundPlanetaryEconomySweepAtUtc)
            {
                return;
            }

            _nextBackgroundPlanetaryEconomySweepAtUtc =
                now + TimeSpan.FromSeconds(5);
            AdvancePlanetaryEconomyLocked();
        }
    }

    private void AdvancePlanetaryEconomyLocked()
    {
        var now = _timeProvider.GetUtcNow();
        if (now <= _planetaryEconomyUpdatedAtUtc)
        {
            return;
        }

        foreach (var inventory in _planetSectorIds
                     .Select(sectorId => _sectors[sectorId])
                     .SelectMany(GetPlanetInventories))
        {
            var liveVersion = inventory.LiveEditInventoryState?.Observe(inventory);
            AdvancePlanetaryTreasuryInterest(inventory, now);
            AdvancePlanetaryProduction(inventory, now);
            inventory.LiveEditInventoryState = liveVersion?.CaptureAutomaticProduction(inventory);
        }

        var completedDays = (now - _planetaryEconomyUpdatedAtUtc).Ticks / TimeSpan.TicksPerDay;
        if (completedDays <= 0)
        {
            return;
        }

        foreach (var sectorId in _planetSectorIds)
        {
            var sector = _sectors[sectorId];
            for (var i = 0; i < sector.Planets.Count; i++)
            {
                ApplyPlanetaryConstructionCycles(sector.GetPlanetInventoryAt(i), completedDays);
            }
        }

        _planetaryEconomyUpdatedAtUtc =
            _planetaryEconomyUpdatedAtUtc.AddTicks(completedDays * TimeSpan.TicksPerDay);
    }

    private static IEnumerable<PlanetInventory> GetPlanetInventories(Sector sector)
    {
        for (var i = 0; i < sector.Planets.Count; i++)
        {
            yield return sector.GetPlanetInventoryAt(i);
        }
    }

    private void RefreshPlanetSectorIndex(Sector sector)
    {
        if (sector.Planets.Count > 0)
        {
            _planetSectorIds.Add(sector.Id);
        }
        else
        {
            _planetSectorIds.Remove(sector.Id);
        }
    }

    private DateTimeOffset CapturePortEconomyState()
    {
        lock (_portEconomyLock)
        {
            return _portEconomyUpdatedAtUtc;
        }
    }

    private void RestorePortEconomyState(
        int snapshotSchemaVersion,
        DateTimeOffset updatedAtUtc)
    {
        lock (_portEconomyLock)
        {
            var now = _timeProvider.GetUtcNow();
            var legacyUpdatedAtUtc = snapshotSchemaVersion < 5 || updatedAtUtc == default
                ? now
                : updatedAtUtc > now ? now : updatedAtUtc;
            _portEconomyUpdatedAtUtc = legacyUpdatedAtUtc;
            foreach (var port in _sectors.Values
                         .Select(sector => sector.Port)
                         .Where(port => port is not null)
                         .Cast<PortInfo>())
            {
                if (snapshotSchemaVersion < 53 || port.LastRegenerationAtUtc == default)
                {
                    port.LastRegenerationAtUtc = legacyUpdatedAtUtc;
                }
                else if (port.LastRegenerationAtUtc > now)
                {
                    port.LastRegenerationAtUtc = now;
                }
            }
        }
    }

    private void AdvancePortEconomy(PortInfo port)
    {
        lock (_portEconomyLock)
        {
            AdvancePortEconomyLocked(port);
        }
    }

    private void AdvancePortEconomyLocked(PortInfo port)
    {
        var now = _timeProvider.GetUtcNow();
        if (port.IsUnderConstruction)
        {
            return;
        }

        if (port.LastRegenerationAtUtc == default)
        {
            port.LastRegenerationAtUtc = now;
            return;
        }

        if (now <= port.LastRegenerationAtUtc)
        {
            return;
        }

        var elapsedTicks = (now - port.LastRegenerationAtUtc).Ticks;
        (port.FuelOre, port.FuelOreRegenerationRemainder) =
            RegeneratePortProduct(
                port.FuelOre,
                port.FuelOreMaximum,
                port.FuelOreRegenerationRemainder,
                elapsedTicks,
                _gameplayRules.PortRegenerationRatePercentPerDay,
                _gameplayRules.MaximumPortRegenerationPercentPerVisit);
        (port.Organics, port.OrganicsRegenerationRemainder) =
            RegeneratePortProduct(
                port.Organics,
                port.OrganicsMaximum,
                port.OrganicsRegenerationRemainder,
                elapsedTicks,
                _gameplayRules.PortRegenerationRatePercentPerDay,
                _gameplayRules.MaximumPortRegenerationPercentPerVisit);
        (port.Equipment, port.EquipmentRegenerationRemainder) =
            RegeneratePortProduct(
                port.Equipment,
                port.EquipmentMaximum,
                port.EquipmentRegenerationRemainder,
                elapsedTicks,
                _gameplayRules.PortRegenerationRatePercentPerDay,
                _gameplayRules.MaximumPortRegenerationPercentPerVisit);
        port.LastRegenerationAtUtc = now;
        _portEconomyUpdatedAtUtc = now;
    }

    private static (int Quantity, long Remainder) RegeneratePortProduct(
        int current,
        int capacity,
        long remainder,
        long elapsedTicks,
        int regenerationRatePercentPerDay,
        int maximumRegenerationPercentPerVisit)
    {
        if (capacity <= 0)
        {
            return (Math.Max(0, current), 0);
        }

        if (current >= capacity || regenerationRatePercentPerDay <= 0 ||
            maximumRegenerationPercentPerVisit <= 0)
        {
            return (Math.Max(0, current), 0);
        }

        const long regenerationDenominator = 100L * TimeSpan.TicksPerDay;
        // Divide elapsed time first so OpenTW-sized integer settings cannot overflow
        // the decimal accumulator before the result saturates at port capacity.
        var generatedExact =
            (decimal)elapsedTicks /
            regenerationDenominator *
            capacity *
            regenerationRatePercentPerDay +
            (decimal)remainder / regenerationDenominator;
        var generated = decimal.Floor(generatedExact);
        var maximumRegeneration = decimal.Floor(
            (decimal)capacity *
            maximumRegenerationPercentPerVisit /
            100);
        var cappedByVisit = generated > maximumRegeneration;
        generated = decimal.Min(generated, maximumRegeneration);
        var next = decimal.Min(capacity, Math.Max(0, current) + generated);
        if (next >= capacity)
        {
            return (capacity, 0);
        }

        return (
            decimal.ToInt32(next),
            cappedByVisit
                ? 0
                : decimal.ToInt64(
                    decimal.Floor(
                        (generatedExact - generated) * regenerationDenominator)));
    }

    private void AdvancePlanetaryProduction(PlanetInventory inventory, DateTimeOffset now)
    {
        if (inventory.ProductionUpdatedAtUtc == default)
        {
            inventory.ProductionUpdatedAtUtc = now;
            return;
        }

        if (now <= inventory.ProductionUpdatedAtUtc)
        {
            return;
        }

        var elapsedTicks = Math.Min(
            (now - inventory.ProductionUpdatedAtUtc).Ticks,
            MaximumPlanetaryProductionCatchUpDays * TimeSpan.TicksPerDay);
        var production = CalculatePlanetDailyProduction(inventory);
        (inventory.FuelOre, inventory.FuelOreProductionRemainder) = AddElapsedProductionToCapacity(
            inventory.FuelOre,
            production.FuelOre,
            inventory.FuelOreProductionRemainder,
            elapsedTicks,
            GetMaximumPlanetProduct(inventory, "Fuel Ore"));
        (inventory.Organics, inventory.OrganicsProductionRemainder) = AddElapsedProductionToCapacity(
            inventory.Organics,
            production.Organics,
            inventory.OrganicsProductionRemainder,
            elapsedTicks,
            GetMaximumPlanetProduct(inventory, "Organics"));
        (inventory.Equipment, inventory.EquipmentProductionRemainder) = AddElapsedProductionToCapacity(
            inventory.Equipment,
            production.Equipment,
            inventory.EquipmentProductionRemainder,
            elapsedTicks,
            GetMaximumPlanetProduct(inventory, "Equipment"));
        (inventory.Fighters, inventory.FighterProductionRemainder) = AddElapsedProductionToCapacity(
            inventory.Fighters,
            production.Fighters,
            inventory.FighterProductionRemainder,
            elapsedTicks,
            GetMaximumPlanetFighters(inventory));

        AdvancePlanetColonistPopulation(inventory, elapsedTicks);

        inventory.ProductionUpdatedAtUtc = now;
    }

    private void AdvancePlanetColonistPopulation(PlanetInventory inventory, long elapsedTicks)
    {
        if (elapsedTicks <= 0)
        {
            return;
        }

        var accumulatedTicks = checked(inventory.ColonistGrowthRemainderTicks + elapsedTicks);
        var elapsedSeconds = accumulatedTicks / TimeSpan.TicksPerSecond;
        inventory.ColonistGrowthRemainderTicks = accumulatedTicks % TimeSpan.TicksPerSecond;
        if (elapsedSeconds < 1)
        {
            return;
        }

        var definition = ResolvePlanetClassDefinition(inventory);
        var elapsedDays = elapsedSeconds / 86_400m;
        var randomGrowthRate = Math.Abs(_randomNext(0, 31) - 10) / 1_000m;
        var hazardDays = StochasticRound(
            elapsedDays * (100 - definition.HabitabilityRating) / 100m);
        var netPopulationRate = randomGrowthRate * elapsedDays -
            hazardDays * definition.HazardLevel / 100m;

        inventory.FuelOreColonists = AdvancePlanetColonistGroup(
            inventory.FuelOreColonists,
            definition.MaximumFuelOreColonists,
            netPopulationRate);
        inventory.OrganicsColonists = AdvancePlanetColonistGroup(
            inventory.OrganicsColonists,
            definition.MaximumOrganicsColonists,
            netPopulationRate);
        inventory.EquipmentColonists = AdvancePlanetColonistGroup(
            inventory.EquipmentColonists,
            definition.MaximumEquipmentColonists,
            netPopulationRate);
    }

    private int AdvancePlanetColonistGroup(int current, int maximum, decimal netPopulationRate)
    {
        if (current <= 0 || maximum <= 0)
        {
            return 0;
        }

        var delta = StochasticRound(current * netPopulationRate);
        return (int)Math.Clamp((long)current + delta, 0, maximum);
    }

    private int StochasticRound(decimal value)
    {
        var absolute = Math.Abs(value);
        var result = decimal.ToInt32(decimal.Truncate(absolute));
        var fraction = absolute - result;
        if (fraction > 0 && _randomNext(0, 1_000_000) / 1_000_000m < fraction)
        {
            result++;
        }

        return value < 0 ? -result : result;
    }

    private static void ApplyPlanetaryConstructionCycles(PlanetInventory inventory, long completedDays)
    {
        AdvanceCitadelConstruction(inventory, completedDays);
        AdvancePlanetaryShieldingConstruction(inventory, completedDays);
    }

    private static (int Quantity, long Remainder) AddElapsedProductionToCapacity(
        int current,
        long dailyProduction,
        long remainder,
        long elapsedTicks,
        int capacity)
    {
        var result = AddElapsedProductionToCapacity(
            Math.Max(0L, current),
            dailyProduction,
            remainder,
            elapsedTicks,
            Math.Max(0L, capacity));
        return ((int)result.Quantity, result.Remainder);
    }

    private static (long Quantity, long Remainder) AddElapsedProductionToCapacity(
        long current,
        long dailyProduction,
        long remainder,
        long elapsedTicks,
        long capacity)
    {
        if (remainder < 0 || remainder >= TimeSpan.TicksPerDay)
        {
            throw new InvalidDataException("OpenTW planet contains an invalid production remainder.");
        }

        if (capacity <= 0)
        {
            return (0, 0);
        }

        if (dailyProduction <= 0 || elapsedTicks <= 0)
        {
            return (Math.Max(0, current), remainder);
        }

        current = Math.Clamp(current, 0, capacity);
        if (current >= capacity)
        {
            return (current, 0);
        }

        var numerator = (decimal)dailyProduction * elapsedTicks + remainder;
        var generated = decimal.Floor(numerator / TimeSpan.TicksPerDay);
        var next = decimal.Min(capacity, current + generated);
        return next >= capacity
            ? (capacity, 0)
            : (decimal.ToInt64(next), decimal.ToInt64(numerator % TimeSpan.TicksPerDay));
    }

    private static void RestorePlanetProductionState(
        PlanetInventory inventory,
        int snapshotSchemaVersion,
        DateTimeOffset now)
    {
        AdvanceCitadelConstruction(inventory, completedDays: 0);

        if (snapshotSchemaVersion < 52 || inventory.ProductionUpdatedAtUtc == default)
        {
            // Legacy snapshots have only a game-wide cursor, which may predate
            // planets and their colonist assignments. Starting at that cursor
            // would grant production for time when the planet did not exist.
            inventory.ProductionUpdatedAtUtc = now;
            inventory.FuelOreProductionRemainder = 0;
            inventory.OrganicsProductionRemainder = 0;
            inventory.EquipmentProductionRemainder = 0;
            inventory.FighterProductionRemainder = 0;
            inventory.ColonistGrowthRemainderTicks = 0;
            return;
        }

        if (inventory.FuelOreProductionRemainder < 0 ||
            inventory.FuelOreProductionRemainder >= TimeSpan.TicksPerDay ||
            inventory.OrganicsProductionRemainder < 0 ||
            inventory.OrganicsProductionRemainder >= TimeSpan.TicksPerDay ||
            inventory.EquipmentProductionRemainder < 0 ||
            inventory.EquipmentProductionRemainder >= TimeSpan.TicksPerDay ||
            inventory.FighterProductionRemainder < 0 ||
            inventory.FighterProductionRemainder >= TimeSpan.TicksPerDay ||
            inventory.ColonistGrowthRemainderTicks < 0 ||
            inventory.ColonistGrowthRemainderTicks >= TimeSpan.TicksPerSecond)
        {
            throw new InvalidDataException("OpenTW snapshot contains invalid planet production state.");
        }

        if (inventory.ProductionUpdatedAtUtc > now)
        {
            inventory.ProductionUpdatedAtUtc = now;
        }
    }

    private PlanetDailyProduction CalculatePlanetDailyProduction(PlanetInventory inventory)
    {
        var profile = GetPlanetProductionProfile(inventory);
        return OpenTwFormulas.CalculatePlanetDailyProduction(
            profile,
            inventory.FuelOreColonists,
            inventory.OrganicsColonists,
            inventory.EquipmentColonists,
            inventory.FuelOreProductionLevelPercent,
            inventory.OrganicsProductionLevelPercent,
            inventory.EquipmentProductionLevelPercent);
    }

    private static int AddProductionToCapacity(
        int current,
        long dailyProduction,
        long completedDays,
        int capacity)
    {
        return (int)AddProductionToCapacity(
            (long)Math.Max(0, current),
            dailyProduction,
            completedDays,
            (long)Math.Max(0, capacity));
    }

    private static long AddProductionToCapacity(
        long current,
        long dailyProduction,
        long completedDays,
        long capacity)
    {
        if (current >= capacity || dailyProduction <= 0 || completedDays <= 0)
        {
            return Math.Clamp(current, 0, capacity);
        }

        var produced = (decimal)dailyProduction * completedDays;
        var next = decimal.Min(capacity, current + produced);
        return decimal.ToInt64(next);
    }

    private static long ApplyPlanetaryTreasuryInterest(long current, long completedDays, decimal dailyRate)
    {
        var balance = Math.Clamp(current, 0, MaximumPlanetaryTreasuryCredits);
        for (long day = 0; day < completedDays && balance > 0; day++)
        {
            var interest = decimal.ToInt64(decimal.Truncate(balance * dailyRate));
            var updatedBalance = Math.Clamp(balance + interest, 0, MaximumPlanetaryTreasuryCredits);
            if (updatedBalance == balance)
            {
                break;
            }

            balance = updatedBalance;
        }

        return balance;
    }

    private void AdvancePlanetaryTreasuryInterest(
        PlanetInventory inventory,
        DateTimeOffset now)
    {
        if (inventory.TreasuryInterestUpdatedAtUtc == default ||
            now <= inventory.TreasuryInterestUpdatedAtUtc)
        {
            inventory.TreasuryInterestUpdatedAtUtc = now;
            return;
        }

        if (inventory.TreasuryCredits <= 0)
        {
            inventory.TreasuryCredits = 0;
            inventory.TreasuryInterestUpdatedAtUtc = now;
            return;
        }

        var dailyRate = ResolvePlanetClassDefinition(inventory).TreasuryDailyInterestPercent / 100m;
        var elapsedTicks = (now - inventory.TreasuryInterestUpdatedAtUtc).Ticks;
        var completedDays = elapsedTicks / TimeSpan.TicksPerDay;
        var remainingTicks = elapsedTicks % TimeSpan.TicksPerDay;
        var balance = ApplyPlanetaryTreasuryInterest(
            inventory.TreasuryCredits,
            completedDays,
            dailyRate);

        if (remainingTicks > 0 && balance > 0)
        {
            var elapsedDayFraction = (decimal)remainingTicks / TimeSpan.TicksPerDay;
            var interest = decimal.ToInt64(decimal.Round(
                balance * dailyRate * elapsedDayFraction,
                decimals: 0,
                MidpointRounding.AwayFromZero));
            balance = Math.Clamp(balance + interest, 0, MaximumPlanetaryTreasuryCredits);
        }

        inventory.TreasuryCredits = balance;
        inventory.TreasuryInterestUpdatedAtUtc = now;
    }

    private static void AdvanceCitadelConstruction(PlanetInventory inventory, long completedDays)
    {
        if (inventory.CitadelUpgradeTargetLevel <= 0)
        {
            return;
        }

        if (inventory.CitadelUpgradeDaysRemaining > 0 && completedDays > 0)
        {
            var elapsed = (int)Math.Min(inventory.CitadelUpgradeDaysRemaining, completedDays);
            inventory.CitadelUpgradeDaysRemaining -= elapsed;
        }

        if (inventory.CitadelUpgradeDaysRemaining > 0)
        {
            return;
        }

        inventory.CitadelLevel = Math.Max(
            inventory.CitadelLevel,
            inventory.CitadelUpgradeTargetLevel);
        if (inventory.CitadelUpgradeTargetLevel >= 5)
        {
            inventory.HasPlanetaryShieldingSystem = true;
        }

        if (inventory.CitadelUpgradeTargetLevel >= 6)
        {
            inventory.HasInterdictorGenerator = true;
        }

        inventory.CitadelUpgradeTargetLevel = 0;
        inventory.CitadelUpgradeDaysRemaining = 0;
    }

    private static void AdvancePlanetaryShieldingConstruction(
        PlanetInventory inventory,
        long completedDays)
    {
        if (inventory.PlanetaryShieldingBuildDaysRemaining <= 0)
        {
            return;
        }

        var elapsed = (int)Math.Min(
            inventory.PlanetaryShieldingBuildDaysRemaining,
            completedDays);
        inventory.PlanetaryShieldingBuildDaysRemaining -= elapsed;
        if (inventory.PlanetaryShieldingBuildDaysRemaining == 0)
        {
            inventory.HasPlanetaryShieldingSystem = true;
        }
    }

    private readonly record struct TerraEconomyState(
        long Colonists,
        DateTimeOffset UpdatedAtUtc,
        long RegenerationRemainder);
}
