using System.Globalization;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private bool _externRequiresCheckpoint;

    public void RequireExternCheckpoint()
    {
        lock (_executionGate) _externRequiresCheckpoint = true;
    }

    private int AdvanceFederationExtern(Action<OpenTwGameSnapshot>? checkpoint = null)
    {
        var now = _timeProvider.GetUtcNow();
        var localNow = TimeZoneInfo.ConvertTime(now, _timeProvider.LocalTimeZone);
        var localLastExtern = TimeZoneInfo.ConvertTime(
            _lastFederationExternAtUtc,
            _timeProvider.LocalTimeZone);
        var externTime = new TimeSpan(
            _gameplayRules.ExternHourLocal,
            _gameplayRules.ExternMinuteLocal,
            0);
        var dueExternDate = DateOnly.FromDateTime(
            localNow.TimeOfDay >= externTime
                ? localNow.Date
                : localNow.Date.AddDays(-1));
        var completedExternDate = DateOnly.FromDateTime(
            localLastExtern.TimeOfDay >= externTime
                ? localLastExtern.Date
                : localLastExtern.Date.AddDays(-1));
        if (_pendingExternAtUtc == default && dueExternDate <= completedExternDate)
        {
            return 0;
        }

        lock (_dailyLogLock)
        {
            if (_pendingExternAtUtc == default)
            {
                // The start snapshot has no EXTERN effects. The finish snapshot
                // replaces it with all effects and the completion timestamp.
                _pendingExternAtUtc = now;
                try { checkpoint?.Invoke(CaptureSnapshotCore(advanceEconomy: false)); }
                catch
                {
                    _pendingExternAtUtc = default;
                    throw;
                }
            }
            return RunExternTransaction(_pendingExternAtUtc, checkpoint);
        }
    }

    private int RunExternTransaction(DateTimeOffset now, Action<OpenTwGameSnapshot>? checkpoint)
    {
        var undo = new ExternUndo(this);
        try
        {
            var changes = ApplyFederationExtern(now, undo);
            _lastFederationExternAtUtc = now;
            _pendingExternAtUtc = default;
            checkpoint?.Invoke(CaptureSnapshotCore(advanceEconomy: false));
            return changes;
        }
        catch
        {
            undo.Restore();
            throw;
        }
    }

    private DateTimeOffset _pendingExternAtUtc;

    private sealed class ExternUndo
    {
        private readonly Dictionary<Sector, Action> _sectors = [];
        private readonly Action _restore;

        public ExternUndo(OpenTwGame game)
        {
            // Keep the player and sector identities used by active sessions.
            var players = game._players.ToArray();
            var restorePlayers = players.Select(pair => pair.Value.CaptureExternUndo(CloneShipState)).ToArray();
            var names = game._playerIdsByName.ToArray();
            var claims = game._activeSessionIdsByPlayerId.ToArray();
            var docked = game._dockedPortNamesByPlayerId.ToArray();
            var corporations = game._corporations.Values.Select(corp =>
            {
                var copy = new CorporationState(corp.Number, corp.Name, corp.CeoName, corp.CeoPlayerId,
                    corp.Password, corp.CreatedAtUtc);
                copy.MemberIds.UnionWith(corp.MemberIds);
                return copy;
            }).ToArray();
            var log = game._dailyLogEntries.ToArray();
            var registry = game._usedPlanetRegistryNumbers.ToArray();
            var lowestRegistry = game._lowestAvailablePlanetRegistryNumber;
            var completedAt = game._lastFederationExternAtUtc;
            var pendingAt = game._pendingExternAtUtc;
            var bustsAt = game._lastPortBustClearAtUtc;
            var highScore = (game._cachedHighScoreReport, game._cachedHighScoreAtUtc);
            var rankings = (game._cachedRankingsReport, game._cachedRankingsAtUtc, game._cachedRankingsShowValues);
            _restore = () =>
            {
                foreach (var restore in restorePlayers) restore();
                Replace(game._players, players);
                Replace(game._playerIdsByName, names);
                Replace(game._activeSessionIdsByPlayerId, claims);
                Replace(game._dockedPortNamesByPlayerId, docked);
                Replace(game._corporations, corporations.Select(corp => KeyValuePair.Create(corp.Number, corp)));
                game._dailyLogEntries.Clear();
                game._dailyLogEntries.AddRange(log);
                game._usedPlanetRegistryNumbers.Clear();
                game._usedPlanetRegistryNumbers.UnionWith(registry);
                game._lowestAvailablePlanetRegistryNumber = lowestRegistry;
                game._lastFederationExternAtUtc = completedAt;
                game._pendingExternAtUtc = pendingAt;
                game._lastPortBustClearAtUtc = bustsAt;
                (game._cachedHighScoreReport, game._cachedHighScoreAtUtc) = highScore;
                (game._cachedRankingsReport, game._cachedRankingsAtUtc, game._cachedRankingsShowValues) = rankings;
            };
        }

        public void CaptureSector(Sector sector)
        {
            if (!_sectors.ContainsKey(sector)) _sectors.Add(sector, sector.CaptureExternUndo());
        }

        public void Restore()
        {
            foreach (var restore in _sectors.Values) restore();
            _restore();
        }

        private static void Replace<TKey, TValue>(IDictionary<TKey, TValue> storage,
            IEnumerable<KeyValuePair<TKey, TValue>> entries)
        {
            storage.Clear();
            foreach (var entry in entries) storage.Add(entry.Key, entry.Value);
        }
    }

    private int ApplyFederationExtern(DateTimeOffset now, ExternUndo undo)
    {
        var clearedAssets = 0;

        // Preserve the established EXTERN phase order. Several phases can mutate the
        // same planets, ports, and traders, so this ordering is gameplay-visible.
        clearedAssets += DeleteInactiveTraders(now, undo);
        clearedAssets += ResolveCloakingDeviceFailures(now);
        clearedAssets += DisbandEmptyCorporations(undo);
        clearedAssets += RegenerateFerrengiForExtern(now, undo);
        clearedAssets += AdvanceStarportConstruction(now, undo);
        clearedAssets += EnforceMixedCorporationExperience(now);
        foreach (var sectorId in GetMajorSpaceLaneSectorIds())
        {
            var sector = _sectors[sectorId];
            clearedAssets += ClearFederationLaneFighters(sector, now, undo);
            clearedAssets += ClearFederationLaneMines(sector, "Armid", now, undo);
            clearedAssets += ClearFederationLaneMines(sector, "Limpet", now, undo);
            clearedAssets += ClearFederationLaneOffensivePlanets(sector, now, undo);
        }

        clearedAssets += EnforceFederationArmamentLimits(now);
        clearedAssets += EnforceFedSpaceShipLimit(now);
        clearedAssets += ResolveUnstablePlanetaryMasses(undo);
        clearedAssets += AdvanceEnvironmentalMaintenance(now, undo);
        clearedAssets += RepossessAbandonedFedSpaceShips(now);
        clearedAssets += ClearScheduledPortBusts(now, undo);

        if (_gameplayRules.HighScoreUpdateMode == ReportUpdateMode.AtExtern)
        {
            RefreshHighScoreReport(now);
        }
        if (_gameplayRules.RankingsUpdateMode == ReportUpdateMode.AtExtern)
        {
            RefreshRankingsReport(now, _cachedRankingsShowValues);
        }

        // Persist the completed extern date even when no prohibited assets existed.
        return Math.Max(1, clearedAssets);
    }

    private int ResolveCloakingDeviceFailures(DateTimeOffset now)
    {
        if (_gameplayRules.CloakFailPercent == 0)
        {
            return 0;
        }

        var failures = 0;
        foreach (var player in _players.Values
                     .Where(candidate =>
                         !candidate.IsAlien &&
                         !candidate.IsOnline &&
                         !candidate.IsEliminated &&
                         candidate.IsCloaked)
                     .OrderBy(candidate => candidate.Id))
        {
            var inactiveFor = now - player.LastActiveAtUtc;
            if (inactiveFor <= TimeSpan.FromHours(24))
            {
                continue;
            }

            var consecutiveDays = Math.Max(1, (int)Math.Floor(inactiveFor.TotalDays));
            var failureChance = (int)Math.Min(
                100L,
                (long)consecutiveDays * _gameplayRules.CloakFailPercent);
            if (_randomNext(1, 101) > failureChance)
            {
                continue;
            }

            player.IsCloaked = false;
            player.PendingGameEntryNotice += "Your Cloaking device failed\r\n";
            failures++;
        }

        return failures;
    }

    private int AdvanceEnvironmentalMaintenance(DateTimeOffset now, ExternUndo undo)
    {
        var gameAgeDays = Math.Max(0L, (long)Math.Floor((now - _createdAtUtc).TotalDays));
        var clearRadiation = gameAgeDays % _gameplayRules.RadiationLifetimeDays == 0;
        var changes = 0;
        foreach (var sector in _sectors.Values.OrderBy(candidate => candidate.Id))
        {
            if (clearRadiation && sector.HasPortRadiation)
            {
                undo.CaptureSector(sector);
                var restoredPortName = sector.DestroyedPortName;
                var restoreSpecialPort = IsExternRestorableSpecialPort(sector);
                sector.ClearPortRadiation(restoreSpecialPort);
                if (restoreSpecialPort)
                {
                    RecordDailyLog(
                        "Federation construction of " +
                        (string.IsNullOrWhiteSpace(restoredPortName)
                            ? sector.Port?.Name ?? "StarPort"
                            : restoredPortName) + " is now complete.");
                }

                changes++;
            }

            if (sector.NavigationHazardPercent <= 0)
            {
                continue;
            }

            var previousHazard = sector.NavigationHazardPercent;
            undo.CaptureSector(sector);
            if (IsFederationArmamentSector(sector.Id))
            {
                sector.RemoveNavigationHazard(previousHazard);
            }
            else
            {
                sector.RemoveNavigationHazard(
                    _gameplayRules.NavigationHazardDispersionPercent);
            }

            if (sector.NavigationHazardPercent != previousHazard)
            {
                changes++;
            }
        }

        return changes;
    }

    private static bool IsExternRestorableSpecialPort(Sector sector)
    {
        if (sector.Id == 1 || sector.DestroyedPortClass == 9)
        {
            return true;
        }

        return sector.DestroyedPortClass == 0 &&
            (sector.DestroyedPortName.Equals("Rylos", StringComparison.OrdinalIgnoreCase) ||
             sector.DestroyedPortName.Equals("Alpha Centauri", StringComparison.OrdinalIgnoreCase));
    }

    private int DeleteInactiveTraders(DateTimeOffset now, ExternUndo undo)
    {
        var deletionThreshold = GetDailyLogLocalDate(now)
            .AddDays(-_gameplayRules.InactiveTraderDeletionDays);
        var inactive = _players.Values
            .Where(player =>
                !player.IsAlien &&
                !player.IsEliminated &&
                !player.IsOnline &&
                GetDailyLogLocalDate(player.LastActiveAtUtc) <= deletionThreshold)
            .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var player in inactive)
        {
            DeleteInactiveTrader(player, undo);
        }

        return inactive.Length;
    }

    private void DeleteInactiveTrader(PlayerState player, ExternUndo? undo = null)
    {
        var corporationNumber = player.CorporationNumber;
        var corporationSurvives = false;
        lock (_corporations)
        {
            if (corporationNumber > 0 &&
                _corporations.TryGetValue(corporationNumber, out var corporation))
            {
                corporation.MemberIds.Remove(player.Id);
                var survivors = corporation.MemberIds
                    .Where(_players.ContainsKey)
                    .Select(id => _players[id])
                    .Where(candidate => !candidate.IsAlien &&
                        candidate.CorporationNumber == corporationNumber)
                    .OrderBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                corporation.MemberIds.IntersectWith(survivors.Select(candidate => candidate.Id));
                if (survivors.Length > 0)
                {
                    corporationSurvives = true;
                    if (corporation.CeoPlayerId == player.Id)
                    {
                        var successor = survivors[0];
                        var replacement = corporation with
                        {
                            CeoName = successor.Name,
                            CeoPlayerId = successor.Id
                        };
                        foreach (var memberId in corporation.MemberIds)
                        {
                            replacement.MemberIds.Add(memberId);
                        }

                        _corporations[corporationNumber] = replacement;
                    }
                }
            }
        }

        foreach (var sector in _sectors.Values)
        {
            if (undo is not null && (sector.FighterOwnerPlayerId == player.Id || sector.ArmidMineOwnerPlayerId == player.Id ||
                sector.LimpetMineOwnerPlayerId == player.Id || sector.Port?.LastBustedPlayerId == player.Id ||
                (!corporationSurvives && corporationNumber > 0 &&
                    (sector.FighterOwnerCorporationNumber == corporationNumber ||
                     sector.ArmidMineOwnerCorporationNumber == corporationNumber ||
                     sector.LimpetMineOwnerCorporationNumber == corporationNumber))))
                undo.CaptureSector(sector);

            if (sector.FighterOwnerPlayerId == player.Id ||
                !corporationSurvives &&
                corporationNumber > 0 &&
                sector.FighterOwnerCorporationNumber == corporationNumber)
            {
                TurnSectorFightersRogue(sector);
            }

            if (sector.ArmidMineOwnerPlayerId == player.Id ||
                !corporationSurvives &&
                corporationNumber > 0 &&
                sector.ArmidMineOwnerCorporationNumber == corporationNumber)
            {
                TurnSectorMinesRogue(sector, "Armid");
            }

            if (sector.LimpetMineOwnerPlayerId == player.Id ||
                !corporationSurvives &&
                corporationNumber > 0 &&
                sector.LimpetMineOwnerCorporationNumber == corporationNumber)
            {
                TurnSectorMinesRogue(sector, "Limpet");
            }

            if (sector.Port?.LastBustedPlayerId == player.Id)
            {
                sector.Port.LastBustedPlayerId = null;
                sector.Port.LastBustedPlayerName = string.Empty;
                sector.Port.LastBustAtUtc = default;
            }

            for (var index = 0; index < sector.Planets.Count; index++)
            {
                var inventory = sector.GetPlanetInventoryAt(index);
                var ownership = inventory.Ownership ?? InferLegacyPlanetOwnership(inventory.OwnerName);
                if (ownership.Kind == PlanetOwnerKind.Trader && ownership.PlayerId == player.Id ||
                    !corporationSurvives && corporationNumber > 0 &&
                    ownership.Kind == PlanetOwnerKind.Corporation && ownership.CorporationNumber == corporationNumber)
                {
                    undo?.CaptureSector(sector);
                    inventory.OwnerName = "Rogue";
                    inventory.Ownership = new(PlanetOwnerKind.Rogue);
                }
            }
        }

        foreach (var candidate in _players.Values)
        {
            candidate.AlienRaceGrudgePlayerIds.Remove(player.Id);
            candidate.AlienSatisfiedGrudgePlayerIds.Remove(player.Id);
        }

        _activeSessionIdsByPlayerId.Remove(player.Id);
        _dockedPortNamesByPlayerId.Remove(player.Id);
        _playerIdsByName.TryRemove(player.AccountName, out _);
        _players.TryRemove(player.Id, out _);
    }

    private int DisbandEmptyCorporations(ExternUndo? undo = null)
    {
        List<(int Number, string Name)> empty;
        lock (_corporations)
        {
            empty = _corporations.Values
                .Where(corporation => !corporation.MemberIds.Any(memberId =>
                    _players.TryGetValue(memberId, out var member) &&
                    !member.IsAlien &&
                    member.CorporationNumber == corporation.Number))
                .Select(corporation => (corporation.Number, corporation.Name))
                .ToList();
            foreach (var corporation in empty)
            {
                _corporations.Remove(corporation.Number);
            }
        }

        foreach (var corporation in empty)
        {
            foreach (var sector in _sectors.Values)
            {
                if (sector.FighterOwnerCorporationNumber == corporation.Number ||
                    sector.ArmidMineOwnerCorporationNumber == corporation.Number ||
                    sector.LimpetMineOwnerCorporationNumber == corporation.Number)
                    undo?.CaptureSector(sector);

                if (sector.FighterOwnerCorporationNumber == corporation.Number)
                {
                    TurnSectorFightersRogue(sector);
                }

                if (sector.ArmidMineOwnerCorporationNumber == corporation.Number)
                {
                    TurnSectorMinesRogue(sector, "Armid");
                }

                if (sector.LimpetMineOwnerCorporationNumber == corporation.Number)
                {
                    TurnSectorMinesRogue(sector, "Limpet");
                }
            }

        }

        return empty.Count;
    }

    private static void TurnSectorFightersRogue(Sector sector)
    {
        sector.FighterOwner = "rogue";
        sector.FighterOwnerPlayerId = null;
        sector.FighterOwnerCorporationNumber = null;
        sector.FighterOwnerAlienId = null;
        sector.FighterOwnerName = "Rogue";
        sector.FighterDisposition = "Offensive";
        sector.FighterTollCredits = 0;
    }

    private static void TurnSectorMinesRogue(Sector sector, string mineType)
    {
        if (mineType == "Armid")
        {
            sector.ArmidMineOwner = "rogue";
            sector.ArmidMineOwnerPlayerId = null;
            sector.ArmidMineOwnerCorporationNumber = null;
            sector.ArmidMineOwnerName = "Rogue";
            return;
        }

        sector.LimpetMineOwner = "rogue";
        sector.LimpetMineOwnerPlayerId = null;
        sector.LimpetMineOwnerCorporationNumber = null;
        sector.LimpetMineOwnerName = "Rogue";
    }

    private int RegenerateFerrengiForExtern(DateTimeOffset now, ExternUndo undo)
    {
        var gameAgeDays = Math.Max(0L, (long)Math.Floor((now - _createdAtUtc).TotalDays));
        var regenerationMaximum = checked(gameAgeDays * 50L);
        var dailyRegeneration = checked(
            regenerationMaximum * _gameplayRules.FerrengiRegenerationPercent / 100L);
        if (!_gameplayRules.InternalFerrengiEnabled ||
            dailyRegeneration <= 0 ||
            FindAlienHomeworldSector("Ferrengi") is not { } homeSectorId ||
            !_sectors.TryGetValue(homeSectorId, out var homeSector))
        {
            return 0;
        }

        var definition = ResolveAlienRaceDefinition("Ferrengi");
        var homeworld = GetPlanetInventories(homeSector)
            .FirstOrDefault(inventory => IsAlienRaceHomeworld(inventory, definition));
        if (homeworld is null)
        {
            return 0;
        }

        // EXTERN totals the 40-slot internal FERRENGI.DAT roster and Ferrengal.
        // Gold aliens are external actors and do not participate in this pool.
        var totalFighters = _classicFerrengiRoster.Aggregate(
            (long)homeworld.Fighters,
            (total, ferrengi) => checked(total + ferrengi.Fighters));

        var actualRegeneration = Math.Min(
            Math.Max(1L, regenerationMaximum - totalFighters),
            dailyRegeneration);
        undo.CaptureSector(homeSector);
        homeworld.Fighters = checked(homeworld.Fighters + actualRegeneration);
        homeworld.MaximumFighters = Math.Max(homeworld.MaximumFighters, homeworld.Fighters);
        return 1;
    }

    private int ClearScheduledPortBusts(DateTimeOffset now, ExternUndo undo)
    {
        var currentDay = GetDailyLogLocalDate(now);
        var createdDay = GetDailyLogLocalDate(_createdAtUtc);
        var lastClearDay = GetDailyLogLocalDate(_lastPortBustClearAtUtc);
        var clearDays = _gameplayRules.PortBustClearDays;
        var gameAgeDays = Math.Max(0, currentDay.DayNumber - createdDay.DayNumber);
        if (gameAgeDays % clearDays != 0 &&
            lastClearDay > currentDay.AddDays(-(clearDays - 1)))
        {
            return 0;
        }

        var cleared = 0;
        foreach (var sector in _sectors.Values)
        {
            if (sector.Port is not { LastBustedPlayerId: not null } port)
            {
                continue;
            }

            undo.CaptureSector(sector);
            port.LastBustedPlayerId = null;
            port.LastBustedPlayerName = string.Empty;
            port.LastBustAtUtc = default;
            cleared++;
        }

        foreach (var player in _players.Values)
        {
            ClearLastPortCrime(player);
        }

        _lastPortBustClearAtUtc = now;
        return Math.Max(1, cleared);
    }

    private int EnforceMixedCorporationExperience(DateTimeOffset now)
    {
        if (!_gameplayRules.MixedCorporationPenaltyEnabled)
        {
            return 0;
        }

        var penalized = 0;
        var eligible = _players.Values
            .Where(player =>
                !player.IsAlien &&
                !player.IsEliminated &&
                player.CorporationNumber > 0)
            .OrderBy(player => player.Id)
            .ToArray();
        foreach (var corporation in eligible.GroupBy(player => player.CorporationNumber))
        {
            var members = corporation.ToArray();
            if (!members.Any(player => player.Alignment < 0) ||
                !members.Any(player => player.Alignment > 1_000))
            {
                continue;
            }

            var averageAlignment = decimal.Truncate(
                members.Sum(player => (decimal)player.Alignment) / members.Length);
            var outlier = averageAlignment >= 0
                ? members.MinBy(player => player.Alignment)!
                : members.MaxBy(player => player.Alignment)!;
            var baseLoss = OpenTwFormulas.CalculateMixedCorpExternExperienceLoss(
                outlier.Alignment);
            foreach (var player in members)
            {
                var experienceLoss = Math.Min(player.Experience, baseLoss);
                if (experienceLoss <= 0)
                {
                    continue;
                }

                player.Experience -= experienceLoss;
                var reportPrefix = averageAlignment >= 0
                    ? player.Id == outlier.Id
                        ? "For harboring a fugitive in your Corp your Experience went down by "
                        : "For consorting with slime in your Corp your Experience went down by "
                    : player.Id == outlier.Id
                        ? "For consorting with do-gooders in your Corp your Experience went down by "
                        : "For having a do-gooder in your Corp your Experience went down by ";
                var report = reportPrefix + experienceLoss.ToString(CultureInfo.InvariantCulture);
                player.Mailbox.Add(new PlayerMailMessage("The Federation", now, [report]));
                if (player.IsOnline)
                {
                    player.PendingSystemNotifications.Enqueue(
                        new PlayerSystemNotification(report));
                }

                penalized++;
            }
        }

        return penalized;
    }

    private int EnforceFederationArmamentLimits(DateTimeOffset now)
    {
        var towed = 0;
        foreach (var player in _players.Values
                     .Where(candidate =>
                         !candidate.IsAlien &&
                         !candidate.IsEliminated &&
                         !candidate.IsEscapePod &&
                         candidate.CurrentPlanetRegistryNumber is null &&
                         candidate.Fighters > 100 &&
                         !HasActiveFederalCommission(candidate) &&
                         IsFederationArmamentSector(candidate.CurrentSectorId))
                     .OrderBy(candidate => candidate.Id)
                     .ToArray())
        {
            if (!_sectors.TryGetValue(player.CurrentSectorId, out var origin) ||
                origin.Warps.Any(IsUnobstructedFederationExit) ||
                SelectFederationTowDestination(player, player.CurrentSectorId) is not { } destination)
            {
                continue;
            }

            MovePlayerToSector(player, destination);
            var directReport =
                "The Federation towed you out of FedSpace for violating the limited armaments regulations";
            player.Mailbox.Add(new PlayerMailMessage("The Federation", now, [directReport]));
            if (player.IsOnline)
            {
                player.PendingSystemNotifications.Enqueue(
                    new PlayerSystemNotification(directReport));
            }

            RecordDailyLog(
                player.Name + " was towed out of FedSpace \r\n" +
                "for violating the limited armaments regulations");
            towed++;
        }

        return towed;
    }

    private int EnforceFedSpaceShipLimit(DateTimeOffset now)
    {
        var towed = 0;
        foreach (var sectorId in GetFedSpaceShipLimitSectorIds())
        {
            while (true)
            {
                var countedShips = GetFederationCountedShipsInSector(sectorId).ToArray();
                if (countedShips.Length <= _gameplayRules.FedSpaceShipLimit)
                {
                    break;
                }

                var candidate = countedShips[_randomNext(0, countedShips.Length)];
                if (SelectFederationTowDestination(candidate.Owner, sectorId) is not { } destination)
                {
                    break;
                }

                TowFedSpaceShip(candidate.Owner, candidate.Ship, destination);

                const string directReport =
                    "The Federation towed you out of FedSpace for violating U.F.P. regulation FS-32.4b";
                candidate.Owner.Mailbox.Add(
                    new PlayerMailMessage("The Federation", now, [directReport]));
                if (candidate.Owner.IsOnline)
                {
                    candidate.Owner.PendingSystemNotifications.Enqueue(
                        new PlayerSystemNotification(directReport));
                }

                RecordDailyLog(
                    candidate.Owner.Name + " was towed out of FedSpace \r\n" +
                    "for violating U.F.P. regulation FS-32.4b");
                towed++;
            }
        }

        return towed;
    }

    private IEnumerable<(PlayerState Owner, PlayerShipState Ship)>
        GetFederationCountedShipsInSector(long sectorId)
    {
        return _players.Values
            .Where(owner => !owner.IsAlien && !owner.IsEliminated && !owner.IsOnline)
            .SelectMany(owner => owner.Ships.Values
                .Where(ship =>
                    owner.ShipId == ship.Id &&
                    ship.SectorId == sectorId &&
                    !ship.IsEscapePod &&
                    owner.CurrentPlanetRegistryNumber is null)
                .Select(ship => (Owner: owner, Ship: ship)));
    }

    private IReadOnlyList<long> GetFedSpaceShipLimitSectorIds()
    {
        return _sectors.Keys
            .Where(IsFederationArmamentSector)
            .Order()
            .ToArray();
    }

    private void TowFedSpaceShip(
        PlayerState owner,
        PlayerShipState ship,
        long destinationSectorId)
    {
        if (owner.ShipId == ship.Id && owner.CurrentSectorId == ship.SectorId)
        {
            MovePlayerToSector(owner, destinationSectorId);
            return;
        }

        ship.SectorId = destinationSectorId;
        PowerDownShipboardInterdictorForMovement(ship);
        if (owner.TowedShipId == ship.Id)
        {
            owner.TowedShipId = null;
        }
    }

    private int RepossessAbandonedFedSpaceShips(DateTimeOffset now)
    {
        var repossessed = 0;
        foreach (var candidate in _players.Values
                     .Where(owner => !owner.IsAlien && !owner.IsEliminated)
                     .SelectMany(owner => owner.Ships.Values
                         .Where(ship =>
                             ship.Id != owner.ShipId &&
                             !ship.IsEscapePod &&
                             IsFederationArmamentSector(ship.SectorId))
                         .Select(ship => (Owner: owner, Ship: ship)))
                     .OrderBy(candidate => candidate.Ship.Id)
                     .ThenBy(candidate => candidate.Owner.Id)
                     .ToArray())
        {
            var owner = candidate.Owner;
            var ship = candidate.Ship;
            var ownerLabel = ship.IsCorporate
                ? owner.CorporationNumber > 0
                    ? "Corp [" + owner.CorporationNumber.ToString(CultureInfo.InvariantCulture) + "]"
                    : "No one"
                : owner.Name;
            var action =
                "We repossessed " + ship.Name + " which you abandoned in FedSpace";

            owner.Mailbox.Add(new PlayerMailMessage("The Federation", now, [action]));
            if (owner.IsOnline)
            {
                owner.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                    "The Federation " + action));
            }

            RecordDailyLog(
                "The Federation Repossessed " + ship.Name +
                " which was abandoned in FedSpace by " + ownerLabel);
            ClearRemovedShipReferences(owner, ship.Id);
            owner.Ships.Remove(ship.Id);
            repossessed++;
        }

        return repossessed;
    }

    private static void ClearRemovedShipReferences(PlayerState owner, int shipId)
    {
        if (owner.TowedShipId == shipId)
        {
            owner.TowedShipId = null;
        }

        if (owner.PendingTowShipId == shipId)
        {
            owner.PendingTowShipId = null;
        }

        if (owner.PendingTransporterShipId == shipId)
        {
            owner.PendingTransporterShipId = null;
        }

        if (owner.PendingShipyardSaleShipId == shipId)
        {
            owner.PendingShipyardSaleShipId = null;
        }
    }

    private int AdvanceStarportConstruction(DateTimeOffset now, ExternUndo undo)
    {
        var changed = 0;
        foreach (var sector in _sectors.Values.OrderBy(candidate => candidate.Id))
        {
            var port = sector.Port;
            if (port is null || !port.IsUnderConstruction || sector.Planets.Count == 0)
            {
                continue;
            }

            var requirements = GetStarportConstructionRequirements(port.Class);
            undo.CaptureSector(sector);
            if (!ConsumePlanetProductsForConstruction(sector, requirements))
            {
                RecordDailyLog("Port " + port.Name + " construction did not advance.");
                changed++;
                continue;
            }

            port.ConstructionDaysRemaining--;
            RecordDailyLog(port.Name + " construction advanced.");
            if (!port.IsUnderConstruction)
            {
                RecordDailyLog(
                    "Port " + port.Name + " opened for business today. (" +
                    GetDailyLogLocalDate(now).ToString("MM/dd/yy", CultureInfo.InvariantCulture) + ")");
            }

            changed++;
        }

        return changed;
    }

    private static (int FuelOre, int Organics, int Equipment)
        GetStarportConstructionRequirements(int portClass) => portClass switch
        {
            1 => (20, 20, 10),
            2 => (20, 10, 20),
            3 => (10, 20, 20),
            4 => (10, 10, 20),
            5 => (10, 20, 10),
            6 => (20, 10, 10),
            7 => (10, 10, 10),
            8 => (20, 20, 20),
            _ => (0, 0, 0)
        };

    private static bool ConsumePlanetProductsForConstruction(
        Sector sector,
        (int FuelOre, int Organics, int Equipment) requirements)
    {
        var fuelOre = requirements.FuelOre;
        var organics = requirements.Organics;
        var equipment = requirements.Equipment;
        foreach (var inventory in GetPlanetInventories(sector))
        {
            var consumedFuelOre = ConsumeAvailable(inventory.FuelOre, fuelOre);
            inventory.FuelOre -= consumedFuelOre;
            fuelOre -= consumedFuelOre;

            var consumedOrganics = ConsumeAvailable(inventory.Organics, organics);
            inventory.Organics -= consumedOrganics;
            organics -= consumedOrganics;

            var consumedEquipment = ConsumeAvailable(inventory.Equipment, equipment);
            inventory.Equipment -= consumedEquipment;
            equipment -= consumedEquipment;
            if (fuelOre == 0 && organics == 0 && equipment == 0)
            {
                break;
            }
        }

        return fuelOre == 0 && organics == 0 && equipment == 0;
    }

    private static int ConsumeAvailable(int available, int requested)
    {
        return Math.Min(Math.Max(0, available), Math.Max(0, requested));
    }

    private bool IsFederationArmamentSector(long sectorId) =>
        sectorId is >= 1 && sectorId <= ProtectedFedSpaceSectorCount ||
        IsStardockSector(sectorId);

    private static bool IsPlayerFedSafe(PlayerState player) =>
        player.Experience < 1_000 && player.Alignment >= 0;

    private bool HasFederationPlayerAttackProtection(PlayerState player, long sectorId) =>
        IsFederationArmamentSector(sectorId) && IsPlayerFedSafe(player);

    private bool IsUnobstructedFederationExit(long sectorId) =>
        _sectors.TryGetValue(sectorId, out var sector) &&
        sector.Fighters == 0 &&
        sector.ArmidMines == 0;

    private long? SelectFederationTowDestination(
        PlayerState owner,
        long originSectorId)
    {
        var candidates = _sectors.Keys
            .Where(sectorId =>
                sectorId != originSectorId &&
                !IsFederationArmamentSector(sectorId) &&
                _sectors.TryGetValue(sectorId, out var sector) &&
                (sector.Fighters <= 0 || IsControlledFighterOwner(sector, owner)) &&
                !HasHostileArmidMines(sector, owner))
            .Order()
            .ToArray();
        if (candidates.Length == 0)
        {
            return null;
        }

        var sourceCompatible = candidates.Where(sectorId => sectorId >= 31).ToArray();
        var eligible = sourceCompatible.Length > 0 ? sourceCompatible : candidates;
        return eligible[_randomNext(0, eligible.Length)];
    }

    private int ResolveUnstablePlanetaryMasses(ExternUndo undo)
    {
        var collisions = 0;
        foreach (var sector in _sectors.Values.OrderBy(candidate => candidate.Id))
        {
            var excess = sector.Planets.Count - _gameplayRules.MaximumPlanetsPerSector;
            if (excess <= 0)
            {
                continue;
            }

            RecordDailyLog(
                "An unstable planetary mass was detected in sector " +
                sector.Id.ToString(CultureInfo.InvariantCulture));

            var collisionChance = Math.Min(100, excess * 10);
            var roll = _randomNext(1, 101);
            if (roll > collisionChance)
            {
                continue;
            }

            ResolvePlanetCollision(sector, undo);
            collisions++;
        }

        return collisions;
    }

    private void ResolvePlanetCollision(Sector sector, ExternUndo undo)
    {
        undo.CaptureSector(sector);
        var firstIndex = _randomNext(0, sector.Planets.Count);
        var secondOffset = _randomNext(0, sector.Planets.Count - 1);
        var secondIndex = secondOffset >= firstIndex ? secondOffset + 1 : secondOffset;

        var firstName = NormalizePlanetName(sector.Planets[firstIndex]);
        var secondName = NormalizePlanetName(sector.Planets[secondIndex]);
        var firstRegistry = sector.GetPlanetInventoryAt(firstIndex).RegistryNumber;
        var secondRegistry = sector.GetPlanetInventoryAt(secondIndex).RegistryNumber;

        RecordDailyLog("Planets " + firstName + " and " + secondName + " collided!");

        foreach (var observer in GetOnlineHumanObservers(sector.Id))
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                "Two planets in this sector just collided!"));
        }

        ClearDestroyedPlanetOccupants(sector.Id, firstRegistry, firstName);
        ClearDestroyedPlanetOccupants(sector.Id, secondRegistry, secondName);

        if (firstIndex < secondIndex)
        {
            sector.RemovePlanetAt(secondIndex);
            sector.RemovePlanetAt(firstIndex);
        }
        else
        {
            sector.RemovePlanetAt(firstIndex);
            sector.RemovePlanetAt(secondIndex);
        }

        ReleasePlanetRegistryNumber(firstRegistry);
        ReleasePlanetRegistryNumber(secondRegistry);
    }

    private void ClearDestroyedPlanetOccupants(
        long sectorId,
        long registryNumber,
        string planetName)
    {
        var occupants = _players.Values.Where(candidate =>
                !candidate.IsAlien &&
                candidate.CurrentSectorId == sectorId &&
                candidate.CurrentPlanetRegistryNumber == registryNumber &&
                (registryNumber > 0 ||
                    string.Equals(
                        NormalizePlanetName(candidate.CurrentPlanetName ?? string.Empty),
                        planetName,
                        StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        foreach (var player in occupants)
        {
            var destroyedShipType = player.ShipType;
            var wasEscapePod = player.IsEscapePod;
            LaunchEscapePod(
                player,
                "The collision",
                salvageOwner: null,
                destroyedShipType,
                hadEscapePod: true,
                wasEscapePod,
                abandonedShip: false,
                notificationPrefix:
                    "The planet " +
                    planetName +
                    " when it collided with another planet!\r\n" +
                    "You barely managed to get away in your Escape pod!\r\n",
                dailyLogText: player.Name + " was on the planet and got blown up!",
                observerDestructionText:
                    player.Name + " appears from the planetary rubble.",
                destructionOutcomeText:
                    "The collision destroyed your " + destroyedShipType + "!!!!");
        }
    }

    private IReadOnlySet<long> GetMajorSpaceLaneSectorIds()
    {
        var endpoints = new[]
            {
                _sectors.ContainsKey(1) ? 1L : (long?)null,
                GetStardockSectorId(),
                FindNamedClassZeroSector("Rylos"),
                FindNamedClassZeroSector("Alpha Centauri")
            }
            .Where(sectorId => sectorId is not null)
            .Select(sectorId => sectorId!.Value)
            .Distinct()
            .ToArray();
        var lanes = endpoints.ToHashSet();

        foreach (var origin in endpoints)
        {
            foreach (var destination in endpoints)
            {
                if (origin != destination)
                {
                    lanes.UnionWith(FindShortestPath(origin, destination));
                }
            }
        }

        return lanes;
    }

    private long? FindNamedClassZeroSector(string portName) =>
        _sectors.Values.FirstOrDefault(sector =>
            sector.Port?.Class == 0 &&
            sector.Port.Name.Equals(portName, StringComparison.OrdinalIgnoreCase))?.Id;

    private int ClearFederationLaneFighters(Sector sector, DateTimeOffset now, ExternUndo undo)
    {
        if (sector.Fighters <= 0)
        {
            return 0;
        }

        var quantity = sector.Fighters;
        undo.CaptureSector(sector);
        var isCorporate = sector.FighterOwnerCorporationNumber is not null;
        var owners = GetHumanFighterOwners(sector);
        ClearSectorFighterOwnership(sector);
        sector.Fighters = 0;
        QueueFederationCleanupReport(
            owners,
            isCorporate,
            quantity,
            "fighters",
            sector.Id,
            now);
        return 1;
    }

    private int ClearFederationLaneMines(
        Sector sector,
        string mineType,
        DateTimeOffset now, ExternUndo undo)
    {
        var quantity = mineType == "Armid"
            ? sector.ArmidMines
            : sector.LimpetMines;
        var ownerCorporationNumber = mineType == "Armid"
            ? sector.ArmidMineOwnerCorporationNumber
            : sector.LimpetMineOwnerCorporationNumber;
        if (quantity <= 0)
        {
            return 0;
        }

        var owners = GetHumanMineOwners(sector, mineType);
        undo.CaptureSector(sector);
        if (mineType == "Armid")
        {
            sector.ArmidMines = 0;
        }
        else
        {
            sector.LimpetMines = 0;
        }

        ClearSectorMineOwner(sector, mineType);
        QueueFederationCleanupReport(
            owners,
            ownerCorporationNumber is not null,
            quantity,
            mineType + " mines",
            sector.Id,
            now);
        return 1;
    }

    private static void QueueFederationCleanupReport(
        IReadOnlyList<PlayerState> owners,
        bool isCorporate,
        long quantity,
        string asset,
        long sectorId,
        DateTimeOffset now)
    {
        var action =
            "We destroyed your" +
            (isCorporate ? " Corp's " : " ") +
            quantity.ToString("N0", CultureInfo.InvariantCulture) +
            " " +
            asset +
            " in sector " +
            sectorId.ToString(CultureInfo.InvariantCulture) +
            ".";
        var warning = asset == "fighters"
            ? "DO NOT deploy fighters on the major Space Lanes!"
            : "DO NOT deploy mines on the major Space Lanes!";

        foreach (var owner in owners)
        {
            owner.Mailbox.Add(new PlayerMailMessage(
                "The Federation",
                now,
                [action, string.Empty, warning]));
            if (owner.IsOnline)
            {
                owner.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                    "The Federation " + action + "\r\n" + warning));
            }
        }
    }

    private int ClearFederationLaneOffensivePlanets(Sector sector, DateTimeOffset now, ExternUndo undo)
    {
        var cleared = 0;
        for (var index = 0; index < sector.Planets.Count; index++)
        {
            var inventory = sector.GetPlanetInventoryAt(index);
            if (inventory.CitadelLevel <= 2 &&
                inventory.CitadelUpgradeTargetLevel <= 2 &&
                inventory.AtmosphericQCannonLevelPercent == 0 &&
                inventory.SectorQCannonLevelPercent == 0 &&
                inventory.QCannonPowerPercent == 0 &&
                !inventory.HasInterdictorGenerator &&
                !inventory.InterdictorActive)
            {
                continue;
            }

            undo.CaptureSector(sector);
            inventory.CitadelLevel = Math.Min(2, inventory.CitadelLevel);
            inventory.CitadelUpgradeTargetLevel = 0;
            inventory.CitadelUpgradeDaysRemaining = 0;
            inventory.AtmosphericQCannonLevelPercent = 0;
            inventory.SectorQCannonLevelPercent = 0;
            inventory.QCannonPowerPercent = 0;
            inventory.HasInterdictorGenerator = false;
            inventory.InterdictorActive = false;

            var action =
                "We destroyed the Quasar Cannon on " +
                NormalizePlanetName(sector.Planets[index]) +
                " in sector " +
                sector.Id.ToString(CultureInfo.InvariantCulture) +
                ".";
            const string warning =
                "DO NOT deploy offensive planets on the Major Space Lanes!";
            foreach (var owner in GetHumanPlanetOwners(inventory))
            {
                owner.Mailbox.Add(new PlayerMailMessage(
                    "The Federation",
                    now,
                    [action, string.Empty, warning]));
                if (owner.IsOnline)
                {
                    owner.PendingSystemNotifications.Enqueue(
                        new PlayerSystemNotification(
                            "The Federation " + action + "\r\n" + warning));
                }
            }

            cleared++;
        }

        return cleared;
    }

    private IReadOnlyList<PlayerState> GetHumanPlanetOwners(PlanetInventory inventory)
    {
        if (inventory.Ownership is { } ownership)
            return GetHumanPlanetOwners(ownership);

        if (TryParsePlanetCorporationNumber(inventory.OwnerName, out var corporationNumber))
        {
            return _players.Values
                .Where(player => !player.IsAlien && player.CorporationNumber == corporationNumber)
                .OrderBy(player => player.Id)
                .ToArray();
        }

        var ownerName = inventory.OwnerName;
        var corporationSuffix = ownerName.LastIndexOf(" [", StringComparison.Ordinal);
        if (corporationSuffix > 0)
        {
            ownerName = ownerName[..corporationSuffix];
        }

        return _players.Values
            .Where(player =>
                !player.IsAlien &&
                player.Name.Equals(ownerName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(player => player.Id)
            .ToArray();
    }

    private IReadOnlyList<PlayerState> GetHumanPlanetOwners(PlanetOwnership ownership) =>
        _players.Values.Where(player => !player.IsAlien && !player.IsObserver &&
            (ownership.Kind == PlanetOwnerKind.Trader && ownership.PlayerId == player.Id ||
                ownership.Kind == PlanetOwnerKind.Corporation && ownership.CorporationNumber == player.CorporationNumber))
            .OrderBy(player => player.Id).ToArray();

    private static bool TryParsePlanetCorporationNumber(
        string ownerName,
        out int corporationNumber)
    {
        corporationNumber = 0;
        var trimmed = ownerName.Trim();
        return trimmed.Length > 2 &&
            trimmed[0] == '[' &&
            trimmed[^1] == ']' &&
            int.TryParse(
                trimmed.AsSpan(1, trimmed.Length - 2),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out corporationNumber) &&
            corporationNumber > 0;
    }
}
