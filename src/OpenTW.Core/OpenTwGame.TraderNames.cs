namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private static string RenderTraderNameConfirmation(string name) => $"Do you mean {name}? ";

    private bool TryReadServiceTraderName(
        PlayerState player,
        string input,
        bool includeEliminated,
        out PlayerState? target,
        out GameCommandResult result,
        bool includeObservers = false)
    {
        var pending = player.IsConfirmingTraderName ? player.PendingTraderNameSelection : null;
        player.PendingTraderNameSelection = null;
        target = null;
        result = new GameCommandResult(string.Empty);
        if (pending is not null && input.Trim().Equals("Y", StringComparison.OrdinalIgnoreCase))
        {
            if (_players.TryGetValue(pending.CandidateId, out var accepted) &&
                !accepted.IsAlien && (includeObservers || !accepted.IsObserver) && (includeEliminated || !accepted.IsEliminated))
                target = accepted;
        }
        else
        {
            var candidates = _players.Values.Where(candidate =>
                !candidate.IsAlien && (includeObservers || !candidate.IsObserver) && (includeEliminated || !candidate.IsEliminated));
            var query = pending?.Query ?? input.Trim();
            if (query.Length == 0) return true;
            if (pending is null)
            {
                target = candidates.FirstOrDefault(candidate => candidate.Name.Equals(query, StringComparison.OrdinalIgnoreCase));
                if (target is not null) return true;
            }

            var next = candidates.Where(candidate =>
                candidate.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                (pending is null || StringComparer.OrdinalIgnoreCase.Compare(candidate.Name, pending.CandidateName) > 0 ||
                    candidate.Name.Equals(pending.CandidateName, StringComparison.OrdinalIgnoreCase) && candidate.Id.CompareTo(pending.CandidateId) > 0))
                .OrderBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(candidate => candidate.Id)
                .FirstOrDefault();
            if (next is not null)
            {
                player.PendingTraderNameSelection = new(player.PromptMode, query, next.Id, next.Name);
                result = new GameCommandResult(RenderTraderNameConfirmation(next.Name));
                return false;
            }
        }

        if (target is null) result = new GameCommandResult("Unknown Trader!\r\n");
        return true;
    }
}
