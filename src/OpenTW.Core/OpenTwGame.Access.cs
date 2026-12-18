using System.Globalization;
using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private GameAccessMode? _lastObservedAccessMode;
    private string? _lastAccessWarningKey;

    public GameAccessScheduleState CurrentAccessScheduleState
    {
        get
        {
            lock (_executionGate)
            {
                return ResolveAccessScheduleState();
            }
        }
    }

    public TraderSessionEntryResult GetSessionAccessResult(string name)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                TryGetRegisteredPlayerLocked(normalizedName, out var candidate);
                return GetSessionAccessResultLocked(candidate);
            }
        }
    }

    public bool TryGetSingleCorporationAccessOffer(
        string name,
        out SingleCorporationAccessOffer? offer)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                if (!TryGetRegisteredPlayerLocked(normalizedName, out var candidate) ||
                    !TryGetSingleCorporationAccessOfferLocked(candidate, out var corporation))
                {
                    offer = null;
                    return false;
                }

                offer = new SingleCorporationAccessOffer(corporation.Number, corporation.Name);
                return true;
            }
        }
    }

    public string RenderAccessSchedule()
    {
        lock (_executionGate)
        {
            var entries = _gameplayRules.AccessSchedule ?? GameAccessSchedule.Default;
            var state = ResolveAccessScheduleState();
            var output = new System.Text.StringBuilder();

            if (ResolveTruceState().WaitingToOpen)
            {
                output.Append("Scheduled opening: ")
                    .Append(TimeZoneInfo.ConvertTime(_gameplayRules.GameOpeningAtUtc!.Value,
                        _timeProvider.LocalTimeZone).ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture))
                    .Append("\r\nPlayers cannot enter before the scheduled opening.\r\n\r\n");
            }

            if (entries.Length == 1)
            {
                output
                    .Append("> All day : ")
                    .Append(GameAccessSchedule.GetModeName(entries[0].Mode))
                    .Append("\r\n");
            }
            else
            {
                for (var index = 0; index < entries.Length; index++)
                {
                    var entry = entries[index];
                    var next = entries[(index + 1) % entries.Length];
                    output
                        .Append(entry == state.CurrentEntry ? "> " : "  ")
                        .Append(entry.StartTime)
                        .Append('-')
                        .Append(next.StartTime)
                        .Append(" : ")
                        .Append(GameAccessSchedule.GetModeName(entry.Mode))
                        .Append("\r\n");
                }
            }

            return output
                .Append("\r\nCurrent time: ")
                .Append(_timeProvider.GetLocalNow().ToString("hh:mm tt", CultureInfo.InvariantCulture))
                .Append("\r\nCurrent mode: ")
                .Append(GameAccessSchedule.GetModeName(state.CurrentMode))
                .Append("\r\n")
                .ToString();
        }
    }

    private TraderSessionEntryResult GetSessionAccessResultLocked(PlayerState? candidate)
    {
        if (candidate is not null &&
            TryGetFutureDatedGameEntryDelayDays(candidate, out _))
        {
            return TraderSessionEntryResult.FutureDatedGameEntry;
        }

        if (candidate is not null)
        {
            ExpirePriorDayDeathDelay(candidate);
        }

        if (candidate is not null && _gameplayRules.DeathDelayEnabled &&
            candidate.DeathDelayUntilUtc > _timeProvider.GetUtcNow())
        {
            return TraderSessionEntryResult.DeathDelayed;
        }

        var mode = ResolveAccessScheduleState().CurrentMode;
        if (mode == GameAccessMode.Multiplayer)
        {
            return TraderSessionEntryResult.Entered;
        }

        if (mode == GameAccessMode.Closed)
        {
            return TraderSessionEntryResult.GameClosed;
        }

        var anchor = GetAccessAnchorPlayer();
        if (anchor is null || candidate?.Id == anchor.Id)
        {
            return TraderSessionEntryResult.Entered;
        }

        if (mode == GameAccessMode.SinglePlayer)
        {
            return TraderSessionEntryResult.SinglePlayerAccessDenied;
        }

        return anchor.CorporationNumber > 0 &&
            candidate is not null &&
            candidate.CorporationNumber == anchor.CorporationNumber
                ? TraderSessionEntryResult.Entered
                : TraderSessionEntryResult.SingleCorporationAccessDenied;
    }

    private void ExpirePriorDayDeathDelay(PlayerState player)
    {
        // Login's calendar-day boundary is independent of when EXTERN completes.
        var today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().Date);
        if (DateOnly.TryParseExact(player.DeathCountLocalDate, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var deathDay) && deathDay < today)
        {
            player.DeathCountLocalDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            player.DeathsOnCurrentLocalDay = 0;
            player.DeathDelayUntilUtc = default;
        }
    }

    private bool TryGetSingleCorporationAccessOfferLocked(
        PlayerState candidate,
        out CorporationState corporation)
    {
        var anchor = GetAccessAnchorPlayer();
        if (ResolveAccessScheduleState().CurrentMode != GameAccessMode.SingleCorporation ||
            candidate.CorporationNumber != 0 ||
            anchor is null ||
            anchor.CorporationNumber <= 0 ||
            !TryGetCorporation(anchor.CorporationNumber, out corporation!))
        {
            corporation = null!;
            return false;
        }

        return true;
    }

    private bool TryJoinSingleCorporationAccessLocked(PlayerState candidate)
    {
        if (!TryGetSingleCorporationAccessOfferLocked(candidate, out var corporation))
        {
            return false;
        }

        lock (_corporations)
        {
            if (!_corporations.TryGetValue(corporation.Number, out var currentCorporation))
            {
                return false;
            }

            currentCorporation.MemberIds.Add(candidate.Id);
            candidate.CorporationNumber = currentCorporation.Number;
            RecordDailyLog(candidate.Name + " joined up with " + currentCorporation.Name + ".");
            return true;
        }
    }

    private GameAccessScheduleState ResolveAccessScheduleState()
    {
        var entries = _gameplayRules.AccessSchedule ?? GameAccessSchedule.Default;
        var opening = ResolveTruceState();
        if (opening.WaitingToOpen)
            return new(GameAccessMode.Closed, new(0, GameAccessMode.Closed),
                new(0, GameAccessMode.Multiplayer), opening.OpeningAtUtc - _timeProvider.GetUtcNow());
        return GameAccessSchedule.Resolve(entries, _timeProvider.GetLocalNow());
    }

    private PlayerState? GetAccessAnchorPlayer()
    {
        return _players.Values
            .Where(player =>
                player.IsOnline &&
                !player.IsAlien &&
                !player.IsEliminated &&
                _activeSessionIdsByPlayerId.ContainsKey(player.Id))
            .OrderBy(player =>
                _sessionClaimedAtUtcByPlayerId.GetValueOrDefault(
                    player.Id,
                    DateTimeOffset.MaxValue))
            .ThenBy(player => player.Id)
            .FirstOrDefault();
    }

    private int AdvanceAccessSchedule()
    {
        var state = ResolveAccessScheduleState();
        var changes = 0;
        var modeChanged = _lastObservedAccessMode is { } previous &&
            previous != state.CurrentMode;

        if (_lastObservedAccessMode != state.CurrentMode)
        {
            _lastObservedAccessMode = state.CurrentMode;
            _lastAccessWarningKey = null;
        }

        var anchor = GetAccessAnchorPlayer();
        foreach (var player in _players.Values
            .Where(player =>
                player.IsOnline &&
                !player.IsAlien &&
                !player.IsEliminated)
            .OrderBy(player => player.Id))
        {
            var allowed = IsPlayerAllowedInMode(player, anchor, state.CurrentMode);
            if (!allowed && _activeSessionIdsByPlayerId.TryGetValue(player.Id, out var sessionId))
            {
                _pendingSessionNotifications[sessionId] = new PlayerSystemNotification(
                    state.CurrentMode == GameAccessMode.Closed && modeChanged
                        ? "This game is now closed!"
                        : "You no longer have access to this game!",
                    ExitToGameMenu: true);
                changes++;
                continue;
            }

            if (modeChanged && allowed)
            {
                player.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
                    "The game is now in " +
                    GameAccessSchedule.GetModeName(state.CurrentMode) +
                    " mode."));
                changes++;
            }
        }

        if (state.NextEntry is null || state.TimeUntilNextEntry is null)
        {
            return changes;
        }

        var secondsRemaining = state.TimeUntilNextEntry.Value.TotalSeconds;
        if (secondsRemaining is <= 0 or > 5 * 60)
        {
            _lastAccessWarningKey = null;
            return changes;
        }

        var minutesRemaining = Math.Max(1, (int)Math.Ceiling(secondsRemaining / 60d));
        var localDate = _timeProvider.GetLocalNow().Date;
        var warningKey = string.Create(
            CultureInfo.InvariantCulture,
            $"{localDate:yyyyMMdd}:{state.NextEntry.StartMinute}:{minutesRemaining}");
        if (warningKey == _lastAccessWarningKey)
        {
            return changes;
        }

        _lastAccessWarningKey = warningKey;
        var nextAnchor = GetAccessAnchorPlayer();
        foreach (var player in _players.Values
            .Where(player => player.IsOnline && !player.IsAlien && !player.IsEliminated)
            .OrderBy(player => player.Id))
        {
            var willBeAllowed = IsPlayerAllowedInMode(player, nextAnchor, state.NextEntry.Mode);
            var warning = RenderAccessWarning(
                state.CurrentMode,
                state.NextEntry.Mode,
                minutesRemaining,
                !willBeAllowed);
            player.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(warning));
            changes++;
        }

        return changes;
    }

    private static bool IsPlayerAllowedInMode(
        PlayerState player,
        PlayerState? anchor,
        GameAccessMode mode)
    {
        return mode switch
        {
            GameAccessMode.Multiplayer => true,
            GameAccessMode.Closed => false,
            GameAccessMode.SinglePlayer => anchor is null || player.Id == anchor.Id,
            GameAccessMode.SingleCorporation =>
                anchor is null ||
                player.Id == anchor.Id ||
                (anchor.CorporationNumber > 0 &&
                 player.CorporationNumber == anchor.CorporationNumber),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
        };
    }

    private static string RenderAccessWarning(
        GameAccessMode currentMode,
        GameAccessMode nextMode,
        int minutesRemaining,
        bool willBeBooted)
    {
        var duration = minutesRemaining == 1
            ? "one minute"
            : minutesRemaining.ToString(CultureInfo.InvariantCulture) + " minutes";
        string warning;
        if (nextMode == GameAccessMode.Closed)
        {
            warning = "Game will close in " + duration + ".";
        }
        else if (nextMode == GameAccessMode.Multiplayer)
        {
            warning = GameAccessSchedule.GetModeName(currentMode) +
                " mode ends in " + duration + ".";
        }
        else
        {
            warning = "Switching to " + GameAccessSchedule.GetModeName(nextMode) +
                " mode in " + duration + ".";
        }

        return willBeBooted ? warning + "  You will be booted!" : warning;
    }
}
