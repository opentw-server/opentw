namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    public int ClearTavernBathroomWall()
    {
        lock (_executionGate)
        {
            var removedPosts = _tavernWall.Count;
            _tavernWall.Clear();

            if (_activeTavernRestroomPlayerId is { } occupantId &&
                _players.TryGetValue(occupantId, out var occupant) &&
                occupant.PromptMode == PromptMode.TavernWallLine)
            {
                occupant.PendingTavernWallPostIndex = -1;
                occupant.TavernConversationCount = 0;
                occupant.PromptMode = PromptMode.TavernWall;
            }

            return removedPosts;
        }
    }
}
