namespace OpenTW.Core;

public sealed record GameTruceState(
    DateTimeOffset? OpeningAtUtc,
    DateTimeOffset? EndsAtUtc,
    bool WaitingToOpen,
    bool Active,
    bool AllowLimpetMines);

public sealed partial class OpenTwGame
{
    public GameTruceState CurrentTruceState
    {
        get { lock (_executionGate) return ResolveTruceState(); }
    }

    private GameTruceState ResolveTruceState()
    {
        var rules = _gameplayRules;
        var now = _timeProvider.GetUtcNow();
        var opening = rules.GameOpeningAtUtc;
        var end = opening is { } start && rules.TruceDurationMinutes > 0
            ? start.AddMinutes(rules.TruceDurationMinutes) : (DateTimeOffset?)null;
        return new(opening, end, opening > now,
            opening <= now && end > now, rules.AllowLimpetMinesDuringTruce);
    }

    private bool IsTruceActive => ResolveTruceState().Active;

    private bool TryRejectTrucePlanetAttack(PlayerState player, out GameCommandResult result)
    {
        if (IsTruceActive && IsHostilePlanet(player, GetCurrentPlanetInventory(player)))
        {
            result = ReturnToPlanet(player, "Attacking enemy planets is not permitted during Truce!\r\n");
            return true;
        }
        result = default!;
        return false;
    }

    private GameCommandResult RejectTruceFighterAttack(PlayerState player)
    {
        player.PromptMode = PromptMode.HostileFighterOption;
        return new("Attacking enemy fighters is not permitted during Truce!\r\n" +
            RenderHostileFighterOptionPrompt(player));
    }

    private GameCommandResult RejectTruceShipAttack(PlayerState player)
    {
        ClearPendingAttack(player);
        return ReturnToCommand(player,
            "Attacking enemy ships is not permitted during Truce!\r\n");
    }

    private bool IsMineDeploymentBlockedByTruce(string mineType) =>
        IsTruceActive && (mineType == "Armid" || !_gameplayRules.AllowLimpetMinesDuringTruce);

    private GameCommandResult RejectTruceMineDeployment(PlayerState player, string mineType)
    {
        player.PendingMineTransfer = null;
        return ReturnToCommand(player, mineType + " mines are not permitted during Truce!\r\n");
    }
}
