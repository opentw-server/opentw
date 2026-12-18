using System.Globalization;
using System.Text;
using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private static readonly TimeSpan FederationPatrolMoveInterval = TimeSpan.FromSeconds(3);

    private readonly object _federationActorLock = new();
    private readonly List<FederationPatrolState> _federationPatrols = [];

    public IReadOnlyList<FederationPatrolState> FederationPatrols
    {
        get
        {
            lock (_executionGate)
            {
                return _federationPatrols.Select(CloneFederationPatrol).ToArray();
            }
        }
    }

    public int AdvanceFederationActors()
    {
        lock (_executionGate)
        {
            lock (_federationActorLock)
            {
                return AdvanceFederationPatrols();
            }
        }
    }

    private void InitializeFederationPatrols()
    {
        var now = _timeProvider.GetUtcNow();
        var usedSectors = new HashSet<long>();
        var intrepidSector = SelectFederationPatrolStartSector(
            usedSectors,
            sector => sector.Id == 1);
        var valiantSector = SelectFederationPatrolStartSector(
            usedSectors,
            sector => sector.Id == GetStardockSectorId());
        var lexingtonSector = SelectFederationPatrolStartSector(
            usedSectors,
            sector => IsFederationSector(sector.Id) && sector.Port is not null);
        var destinySector = SelectFederationPatrolStartSector(
            usedSectors,
            sector => !IsFederationSector(sector.Id));

        _federationPatrols.AddRange(
        [
            CreateFederationPatrol(
                "intrepid",
                "Captain Zyrain",
                "The U.S.S. Intrepid",
                75_000,
                489,
                30,
                intrepidSector,
                now),
            CreateFederationPatrol(
                "valiant",
                "Fleet Admiral Clausewitz",
                "The U.S.S. Valiant",
                50_000,
                512,
                30,
                valiantSector,
                now),
            CreateFederationPatrol(
                "lexington",
                "Admiral Nelson",
                "The U.S.S. Lexington",
                65_000,
                462,
                30,
                lexingtonSector,
                now),
            CreateFederationPatrol(
                "destiny",
                "Captain Wilson",
                "The U.S.S. Destiny",
                45_000,
                380,
                100,
                destinySector,
                now)
        ]);
    }

    private long SelectFederationPatrolStartSector(
        HashSet<long> usedSectors,
        Func<Sector, bool> preferred)
    {
        var sectorId = _sectors.Values
            .Where(sector => !usedSectors.Contains(sector.Id) && preferred(sector))
            .OrderBy(sector => sector.Id)
            .Select(sector => (long?)sector.Id)
            .FirstOrDefault()
            ?? _sectors.Values
                .Where(sector => !usedSectors.Contains(sector.Id))
                .OrderBy(sector => sector.Id)
                .Select(sector => (long?)sector.Id)
                .FirstOrDefault()
            ?? _sectors.Keys.Min();
        usedSectors.Add(sectorId);
        return sectorId;
    }

    private static FederationPatrolState CreateFederationPatrol(
        string id,
        string captainName,
        string shipName,
        long fighters,
        int density,
        int movePercent,
        long sectorId,
        DateTimeOffset now) =>
        new(id, captainName, shipName, fighters, density, movePercent)
        {
            CurrentSectorId = sectorId,
            NextMoveAtUtc = now + FederationPatrolMoveInterval
        };

    private int AdvanceFederationPatrols()
    {
        var now = _timeProvider.GetUtcNow();
        var changed = 0;
        foreach (var patrol in _federationPatrols.OrderBy(candidate => candidate.Id, StringComparer.Ordinal))
        {
            if (patrol.NextMoveAtUtc == default)
            {
                patrol.NextMoveAtUtc = now + FederationPatrolMoveInterval;
                changed++;
                continue;
            }

            if (patrol.NextMoveAtUtc > now ||
                !_sectors.TryGetValue(patrol.CurrentSectorId, out var currentSector))
            {
                continue;
            }

            patrol.NextMoveAtUtc = now + FederationPatrolMoveInterval;
            changed++;
            if (_randomNext(0, 100) >= patrol.MovePercent)
            {
                continue;
            }

            var destinations = currentSector.Warps
                .Where(_sectors.ContainsKey)
                .Order()
                .ToArray();
            if (destinations.Length == 0)
            {
                continue;
            }

            var departureObservers = GetOnlineHumanObservers(patrol.CurrentSectorId);
            var destination = destinations[_randomNext(0, destinations.Length)];
            patrol.PreviousSectorId = patrol.CurrentSectorId;
            patrol.CurrentSectorId = destination;
            patrol.MoveCounter = unchecked(patrol.MoveCounter + 1);
            QueueFederationPatrolMovementNotifications(
                patrol,
                departureObservers,
                GetOnlineHumanObservers(destination));
        }

        return changed;
    }

    private static void QueueFederationPatrolMovementNotifications(
        FederationPatrolState patrol,
        IReadOnlyList<PlayerState> departureObservers,
        IReadOnlyList<PlayerState> arrivalObservers)
    {
        foreach (var observer in departureObservers)
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                patrol.CaptainName + " warps out of the sector."));
        }

        foreach (var observer in arrivalObservers)
        {
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                patrol.CaptainName + " warps into the sector."));
        }
    }

    private IEnumerable<FederationPatrolState> GetFederationPatrolsInSector(long sectorId) =>
        _federationPatrols
            .Where(patrol => patrol.CurrentSectorId == sectorId)
            .OrderBy(patrol => patrol.CaptainName, StringComparer.OrdinalIgnoreCase);

    private GameCommandResult FinishFederalShipSectorProcessing(PlayerState player, TerminalOutput leadingOutput)
    {
        var output = new StringBuilder();
        var result = ApplyFederalShipCompliance(player, output)
            ?? new GameCommandResult(output.Append(RenderActivePrompt(player)).ToString());
        return result with { Output = leadingOutput.Append(result.Output) };
    }

    public GameCommandResult CompleteGameEntry(PlayerState player, bool renderInitialSector = true)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_executionGate)
        {
            if (player.IsObserver || TryResolveCurrentPlanet(player, out _, out _))
            {
                return new GameCommandResult(renderInitialSector
                    ? RenderInitialSectorCore(player)
                    : RenderActivePrompt(player));
            }

            player.CurrentPlanetName = null;
            player.CurrentPlanetRegistryNumber = null;
            player.IsInCitadel = false;
            player.PromptMode = PromptMode.Command;
            var output = new StringBuilder();
            if (renderInitialSector)
            {
                AdvancePlanetaryEconomy();
                output.Append(RenderSector(player.CurrentSectorId, player)).Append("\r\n");
            }

            return ApplyFederalShipCompliance(player, output)
                ?? new GameCommandResult(output.Append(RenderActivePrompt(player)).ToString());
        }
    }

    // Check compliance at the end of sector processing, not on every input byte.
    private GameCommandResult? ApplyFederalShipCompliance(
        PlayerState player,
        StringBuilder output)
    {
        if (player.IsAlien ||
            player.IsObserver ||
            player.IsEliminated ||
            IsLandedOnPlanet(player) ||
            FindCurrentShipClass(player) is not { RequiresFederalCommission: true } shipClass)
        {
            return null;
        }

        var isRedViolation = player.Alignment < 0;
        var isExperienceViolation = !isRedViolation && player.Experience < shipClass.RequiredExperience;
        if (!isRedViolation && !isExperienceViolation)
        {
            return null;
        }

        var patrol = FindFederalShipEnforcementPatrol(player.CurrentSectorId);
        if (patrol is null && RollFederalShipEnforcement())
        {
            patrol = MoveFederalShipEnforcementPatrol(player.CurrentSectorId);
        }

        if (patrol is not null)
        {
            player.PendingAutopilotPath = [];
            ClearPendingTransWarp(player);
            ClearPendingTransporterSelection(player);
            player.PromptMode = PromptMode.Command;
            var result = new GameCommandResult(output.ToString());
            var forfeit = isRedViolation
                ? ApplyBetrayedCommissionForfeit(player, patrol, result)
                : ApplyUnderqualifiedFederalShipForfeit(player, result);
            return forfeit.ExitToGameMenu
                ? forfeit
                : forfeit with
                {
                    Output = forfeit.Output.Append(TerminalOutput.FromText(RenderCommandPrompt(player)))
                };
        }

        var warningRoll = _randomNext(1, 101) <= 20;
        if (!warningRoll &&
            player.CurrentSectorId > 10 &&
            !IsStardockSector(player.CurrentSectorId))
        {
            return null;
        }

        var warning = isRedViolation
            ? "\r\nIncoming Transmission from Federation HQ...\r\n\r\n" +
              "\"You have betrayed your Federal Commission!  Return that vessel to\"\r\n" +
              "\"the StarDock or face the consequences!\"\r\n\r\n"
            : "\r\nIncoming Transmission from Federation HQ...\r\n\r\n" +
              "\"You are not commissioned to captain that ship!  Return that FedShip to\"\r\n" +
              "\"the StarDock or face the consequences!\"\r\n\r\n";
        output.Append(warning);
        return null;
    }

    private FederationPatrolState? FindFederalShipEnforcementPatrol(long sectorId) =>
        _federationPatrols
            .Take(3)
            .FirstOrDefault(patrol => patrol.CurrentSectorId == sectorId);

    private bool RollFederalShipEnforcement() =>
        _randomNext(1, 10_001) <= 1_250;

    private FederationPatrolState? MoveFederalShipEnforcementPatrol(long destinationSectorId)
    {
        if (_federationPatrols.Count < 3)
        {
            return null;
        }

        var patrol = _federationPatrols[_randomNext(1, 3)];
        var departureObservers = GetOnlineHumanObservers(patrol.CurrentSectorId);
        patrol.PreviousSectorId = patrol.CurrentSectorId;
        patrol.CurrentSectorId = destinationSectorId;
        patrol.NextMoveAtUtc = _timeProvider.GetUtcNow() + FederationPatrolMoveInterval;
        patrol.MoveCounter = unchecked(patrol.MoveCounter + 1);
        QueueFederationPatrolMovementNotifications(
            patrol,
            departureObservers,
            GetOnlineHumanObservers(destinationSectorId));
        return patrol;
    }

    private GameCommandResult ApplyUnderqualifiedFederalShipForfeit(
        PlayerState player,
        GameCommandResult result)
    {
        SyncCurrentShip(player);
        ReleaseOutgoingTow(player, notifyTarget: true);
        ReleaseIncomingMannedTow(player, notifyTower: true);
        var shipId = player.ShipId;
        var sectorId = player.CurrentSectorId;
        var pod = CreateEscapePodShip(player, shipId, player.ShipType, sectorId);
        player.Ships[shipId] = pod;
        ApplyShip(player, pod);
        player.Experience = CalculateFederalShipForfeitExperience(player.Experience);
        player.CurrentPlanetName = null;
        player.CurrentPlanetRegistryNumber = null;
        player.IsInCitadel = false;
        SyncCurrentShip(player);

        const string forfeit =
            "\r\n\"You have been demoted and your ship is forfeit\"\r\n\r\n" +
            "You are quietly escorted from the bridge and placed into an escape pod.\r\n";
        return result with { Output = result.Output.Append(TerminalOutput.FromText(forfeit)) };
    }

    private GameCommandResult ApplyBetrayedCommissionForfeit(
        PlayerState player,
        FederationPatrolState patrol,
        GameCommandResult result)
    {
        var destroyedShipType = player.ShipType;
        var forfeit =
            "\r\nAll Systems Down! Fighters inactive!\r\n\r\n" +
            "OH NO! THE " + patrol.CaptainName.ToUpperInvariant() + " IS FIRING ON US!\r\n\r\n";
        // Use the normal escape-pod resolver for a repossessed ship.
        var eliminated = LaunchEscapePod(
            player,
            patrol.CaptainName,
            salvageOwner: null,
            destroyedShipType,
            player.HasEscapePod,
            player.IsEscapePod,
            abandonedShip: false,
            notificationPrefix: forfeit,
            dailyLogText: patrol.CaptainName + " DESTROYED " + player.Name + "'s " + destroyedShipType + ".");
        // Dispatch can enqueue a patrol-arrival notice before the defeat notice.
        // Deliver both without the asynchronous reader's per-notice prompts.
        var notifications = new StringBuilder();
        while (player.PendingSystemNotifications.TryDequeue(out var notification))
        {
            notifications.Append("\r\n").Append(notification.Text).Append("\r\n\r\n");
        }
        var output = TerminalOutput.FromText(notifications.Length > 0 ? notifications.ToString() : forfeit);
        return result with
        {
            Output = result.Output.Append(output),
            ExitToGameMenu = eliminated
        };
    }

    private static long CalculateFederalShipForfeitExperience(long experience)
    {
        if (experience < 2)
        {
            return 0;
        }

        var highestPowerOfTwo = 1L << (int)(63 - long.LeadingZeroCount(experience));
        return highestPowerOfTwo >> 1;
    }

    private FederationPatrolState? ResolvePendingFederationAttackTarget(PlayerState player)
    {
        if (string.IsNullOrWhiteSpace(player.PendingFederationPatrolId))
        {
            return null;
        }

        return _federationPatrols.FirstOrDefault(patrol =>
            patrol.Id.Equals(player.PendingFederationPatrolId, StringComparison.OrdinalIgnoreCase) &&
            patrol.CurrentSectorId == player.CurrentSectorId);
    }

    private GameCommandResult ResolveFederationPatrolAttack(
        PlayerState player,
        FederationPatrolState patrol)
    {
        foreach (var observer in GetOnlineHumanObservers(player.CurrentSectorId))
        {
            if (observer.Id == player.Id)
            {
                continue;
            }

            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                player.Name + " is powering up weapons systems!"));
            observer.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                player.Name + " launches a wave of fighters at " + patrol.CaptainName));
        }

        var destroyedShipType = player.ShipType;
        var hadEscapePod = player.HasEscapePod;
        var wasEscapePod = player.IsEscapePod;
        var attackText =
            "Yes\r\n\r\n" +
            "All Systems Down! Fighters inactive!\r\n\r\n" +
            "OH NO! THE " + patrol.CaptainName.ToUpperInvariant() + " IS FIRING ON US!\r\n\r\n" +
            "For this futile attempt your alignment went down by 10 point(s).\r\n";
        var eliminated = LaunchEscapePod(
            player,
            patrol.CaptainName,
            salvageOwner: null,
            destroyedShipType,
            hadEscapePod,
            wasEscapePod,
            abandonedShip: false,
            notificationPrefix: attackText,
            dailyLogText:
                patrol.CaptainName + " DESTROYED " + player.Name + "'s " + destroyedShipType + ".",
            destructionOutcomeText:
                patrol.CaptainName + " destroyed your " + destroyedShipType + "!!!");
        player.Alignment = checked(player.Alignment - 10);
        RefreshFederalCommission(player);
        ClearPendingAttack(player);

        if (TryDequeueSystemNotificationCore(player, out var notification, out _))
        {
            return new GameCommandResult(notification, ExitToGameMenu: eliminated);
        }

        return new GameCommandResult(
            attackText +
            RenderCommandPrompt(player),
            ExitToGameMenu: eliminated);
    }

    private static FederationPatrolState CloneFederationPatrol(FederationPatrolState patrol) =>
        patrol with
        {
            PreviousSectorId = patrol.PreviousSectorId,
            NextMoveAtUtc = patrol.NextMoveAtUtc,
            MoveCounter = patrol.MoveCounter
        };
}
