namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    public const int TurnsPerDay = GameplayRuleSettings.DefaultTurnsPerDay;
    public const int TurnBankDays = GameplayRuleSettings.DefaultTurnAccumulationDays + 1;

    private bool IsShipPhotonDisabled(PlayerState player) =>
        player.PhotonDisabledUntil is { } until && _timeProvider.GetUtcNow() < until ||
        !_gameplayRules.UnlimitedTurns && player.Turns == 0 &&
        player.PendingPhotonHitNotification.Length > 0;

    private bool CanPerformTurnConsumingShipAction(PlayerState player, int requiredTurns = 1) =>
        !IsShipPhotonDisabled(player) && HasTurnsForMovement(player, requiredTurns);

    private void AdvancePlayerTurns(PlayerState player)
    {
        var now = _timeProvider.GetUtcNow();

        if (_gameplayRules.UnlimitedTurns)
        {
            player.Turns = -1;
            player.LastTurnAccrualAtUtc = now;
            return;
        }

        if (player.Turns < 0)
        {
            player.LastTurnAccrualAtUtc = now;
            return;
        }

        if (player.LastTurnAccrualAtUtc == default ||
            now <= player.LastTurnAccrualAtUtc)
        {
            player.LastTurnAccrualAtUtc = now;
            return;
        }

        var maximumBankedTurns = _gameplayRules.MaximumBankedTurns;
        if (player.Turns >= maximumBankedTurns)
        {
            player.LastTurnAccrualAtUtc = now;
            return;
        }

        // Hourly boundaries distribute fractional TurnsPerDay/24 without losing
        // the remainder, including across saves and rates below 24 turns/day.
        var currentHour = now.UtcTicks / TimeSpan.TicksPerHour;
        var previousHour = player.LastTurnAccrualAtUtc.UtcTicks / TimeSpan.TicksPerHour;
        var availableTurns = currentHour * _gameplayRules.TurnsPerDay / 24 -
            previousHour * _gameplayRules.TurnsPerDay / 24;
        if (availableTurns <= 0)
        {
            return;
        }

        var awardedTurns = (int)Math.Min(
            availableTurns,
            maximumBankedTurns - player.Turns);
        player.Turns += awardedTurns;
        player.LastTurnAccrualAtUtc = now;
    }
}
