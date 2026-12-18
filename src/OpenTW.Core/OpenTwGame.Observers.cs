using System.Globalization;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    public IReadOnlyList<string> ObserverEligibleAccountNames
    {
        get
        {
            lock (_executionGate)
            {
                return _observerEligibleAccountNames
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
        }
    }

    public bool IsObserverEligibleAccount(string accountName)
    {
        var normalized = NormalizeTraderName(accountName);
        lock (_executionGate)
        {
            return _observerEligibleAccountNames.Contains(normalized);
        }
    }

    public bool SetObserverEligibility(string accountName, bool enabled)
    {
        var normalized = NormalizeObserverAccountName(accountName);
        lock (_executionGate)
        {
            return enabled
                ? _observerEligibleAccountNames.Add(normalized)
                : _observerEligibleAccountNames.Remove(normalized);
        }
    }

    public PlayerState RegisterObserverForSession(
        string accountName,
        string password,
        Guid sessionId)
    {
        lock (_executionGate)
        {
            var accessResult = GetSessionAccessResultLocked(candidate: null);
            if (accessResult != TraderSessionEntryResult.Entered)
            {
                throw new GameAccessDeniedException(accessResult);
            }

            var normalizedAccountName = NormalizeObserverAccountName(accountName);
            lock (_playerRegistrationLock)
            {
                if (!_observerEligibleAccountNames.Contains(normalizedAccountName))
                {
                    throw new InvalidOperationException(
                        $"Account '{normalizedAccountName}' is not Observer eligible.");
                }

                if (TryGetRegisteredPlayerLocked(normalizedAccountName, out _))
                {
                    throw new InvalidOperationException(
                        $"Trader '{normalizedAccountName}' is already registered.");
                }

                var now = _timeProvider.GetUtcNow();
                var player = new PlayerState(
                    Guid.NewGuid(),
                    normalizedAccountName,
                    currentSectorId: 1,
                    normalizedAccountName)
                {
                    TraderNumber = 0,
                    AccountPasswordHash = PlayerAccountPassword.Hash(password),
                    IsObserver = true,
                    IsOnline = true,
                    ShipName = "Observer Ship",
                    ShipType = "Observer Ship",
                    Credits = 0,
                    Turns = -1,
                    Holds = 0,
                    MaxHolds = 0,
                    Fighters = 0,
                    MaxFighters = 0,
                    MaxFightersPerAttack = 0,
                    Shields = 0,
                    MaxShields = 0,
                    TurnsPerWarp = 0,
                    CanLandOnPlanets = false,
                    HasEscapePod = false,
                    LastTurnAccrualAtUtc = now,
                    LastActiveAtUtc = now
                };

                player.Ships.Clear();
                player.Ships[player.ShipId] = new PlayerShipState(
                    player.ShipId,
                    player.ShipName,
                    player.ShipType,
                    player.CurrentSectorId)
                {
                    Holds = 0,
                    MaxHolds = 0,
                    Fighters = 0,
                    MaxFighters = 0,
                    MaxFightersPerAttack = 0,
                    Shields = 0,
                    MaxShields = 0,
                    TurnsPerWarp = 0,
                    CanLandOnPlanets = false,
                    HasEscapePod = false,
                    BuiltAtUtc = now
                };
                player.KnownSectorIds.Add(player.CurrentSectorId);
                player.ExploredSectorIds.Add(player.CurrentSectorId);
                foreach (var warp in _sectors[player.CurrentSectorId].Warps)
                {
                    player.KnownSectorIds.Add(warp);
                }

                _players[player.Id] = player;
                _playerIdsByName[normalizedAccountName] = player.Id;
                ClaimTraderSessionLocked(player, sessionId);
                QueueGameEventForObservers(player, player.Name + " enters the game as an Observer.");
                return player;
            }
        }
    }

    private static string NormalizeObserverAccountName(string accountName)
    {
        var normalized = NormalizeTraderName(accountName);
        if (normalized.Length > 45 || normalized.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Observer account names must contain 1 to 45 printable characters.",
                nameof(accountName));
        }

        return normalized;
    }

    private GameCommandResult ExecuteObserverCommand(
        PlayerState player,
        string input,
        string command)
    {
        if (player.PromptMode == PromptMode.HailingFrequencyTarget)
        {
            return ExecuteHailingFrequencyTargetPrompt(player, input);
        }

        if (player.PromptMode == PromptMode.HailingFrequencyConfirmation)
        {
            return ExecuteHailingFrequencyConfirmationPrompt(player, command);
        }

        if (player.PromptMode == PromptMode.MoveDestination)
        {
            return ExecuteObserverMoveDestination(player, command);
        }

        if (player.PromptMode == PromptMode.QuitConfirmation)
        {
            return ExecuteQuitConfirmation(player, command);
        }

        if (player.PromptMode == PromptMode.Stardock)
        {
            return command.Equals("Q", StringComparison.OrdinalIgnoreCase)
                ? LeaveStardock(player)
                : command is "?" or "!"
                    ? new GameCommandResult(RenderStardockHelp() + "\r\n" + RenderStardockPrompt())
                    : ObserverCommandUnavailable(player);
        }

        if (player.PromptMode != PromptMode.Command)
        {
            player.PromptMode = PromptMode.Command;
            return ObserverCommandUnavailable(player);
        }

        if (command.Length > 0 && command[0] is '/' or '#' or '*' or '@' or '$' or ';' or '\'' or '`' or '=')
        {
            return ExecuteGlobalCommand(player, command)
                ?? ObserverCommandUnavailable(player);
        }

        if (command.Length == 0 || command.Equals("0", StringComparison.Ordinal) ||
            command.Equals("D", StringComparison.OrdinalIgnoreCase))
        {
            return new GameCommandResult(
                "<Re-Display>\r\n\r\n" +
                RenderSector(player.CurrentSectorId, player) + "\r\n" +
                RenderCommandPrompt(player));
        }

        if (long.TryParse(command, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sectorId))
        {
            return MoveObserverToSector(player, sectorId);
        }

        return command.ToUpperInvariant() switch
        {
            "?" or "!" => new GameCommandResult(RenderHelp() + "\r\n" + RenderCommandPrompt(player)),
            "<" when player.PreviousSectorId is { } previous => MoveObserverToSector(player, previous),
            "<" => ObserverCommandUnavailable(player),
            "I" => new GameCommandResult(RenderInfo(player) + "\r\n" + RenderCommandPrompt(player)),
            "M" => EnterMovePrompt(player),
            "P" => EnterObserverPort(player),
            "Q" => EnterQuitPrompt(player),
            "V" => new GameCommandResult(
                RenderFullScreenReport(RenderGameStatus() + "\r\n" + RenderCommandPrompt(player))),
            _ => ObserverCommandUnavailable(player)
        };
    }

    private GameCommandResult ExecuteObserverMoveDestination(PlayerState player, string command)
    {
        var destination = command.Trim();
        if (!long.TryParse(destination, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sectorId) ||
            !_sectors.ContainsKey(sectorId))
        {
            return new GameCommandResult(RenderMoveDestinationPrompt(player));
        }

        return MoveObserverToSector(player, sectorId);
    }

    private GameCommandResult MoveObserverToSector(PlayerState player, long destinationSectorId)
    {
        player.PromptMode = PromptMode.Command;
        if (!_sectors.TryGetValue(destinationSectorId, out _))
        {
            return new GameCommandResult(
                "That sector does not exist.\r\n" + RenderCommandPrompt(player));
        }

        if (destinationSectorId == player.CurrentSectorId)
        {
            return new GameCommandResult(
                "<Move>\r\nYou are already in that sector!\r\n\r\n" + RenderCommandPrompt(player));
        }

        var origin = _sectors[player.CurrentSectorId];
        if (!origin.Warps.Contains(destinationSectorId))
        {
            player.MovePromptDefaultSectorId = destinationSectorId;
            return new GameCommandResult(
                "<Move>\r\n" +
                "Warping to Sector " + destinationSectorId.ToString(CultureInfo.InvariantCulture) + " \r\n\r\n" +
                "That Warp Lane is not adjacent.\r\n" +
                RenderCommandPrompt(player));
        }

        player.PreviousSectorId = player.CurrentSectorId;
        player.CurrentSectorId = destinationSectorId;
        player.KnownSectorIds.Add(destinationSectorId);
        player.ExploredSectorIds.Add(destinationSectorId);
        foreach (var warp in _sectors[destinationSectorId].Warps)
        {
            player.KnownSectorIds.Add(warp);
        }
        SyncCurrentShip(player);

        return new GameCommandResult(
            "<Move>\r\n" +
            "Warping to Sector " + destinationSectorId.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n" +
            RenderSector(destinationSectorId, player) + "\r\n" +
            RenderCommandPrompt(player));
    }

    private GameCommandResult EnterObserverPort(PlayerState player)
    {
        if (!IsStardockSector(player.CurrentSectorId) ||
            _sectors[player.CurrentSectorId].Port is not { Class: 9 })
        {
            return new GameCommandResult(
                "An Observer only has access to StarDock.\r\n" + RenderCommandPrompt(player));
        }

        return EnterStardock(player);
    }

    private GameCommandResult ObserverCommandUnavailable(PlayerState player)
    {
        return new GameCommandResult(
            "This command not available to an Observer.\r\n" + RenderActivePrompt(player));
    }
}
