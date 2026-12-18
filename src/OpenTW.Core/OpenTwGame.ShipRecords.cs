namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private static int NextOwnedShipId(PlayerState owner)
    {
        var highest = owner.Ships.Keys.DefaultIfEmpty(0).Max();
        if (highest < int.MaxValue) return Math.Max(0, highest) + 1;

        // An occupied maximum ID must not wrap a new record into a negative ID.
        var searchLimit = Math.Min(int.MaxValue, (long)owner.Ships.Count + 1);
        for (var candidate = 1L; candidate <= searchLimit; candidate++)
            if (!owner.Ships.ContainsKey((int)candidate)) return (int)candidate;
        throw new GameShipCapacityExceededException();
    }
}
