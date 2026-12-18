using OpenTW.Core;
using OpenTW.Protocol;
using OpenTW.Server;

internal static class AdminSessionDisconnectRaceTests
{
    public static void Run()
    {
        var registry = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
        var games = new Dictionary<string, OpenTwGame> { ["A"] = OpenTwGame.CreateDemo() };
        var first = new OpenTwSession(games);
        var second = new OpenTwSession(games);
        using var firstCancellation = new CancellationTokenSource();
        using var secondCancellation = new CancellationTokenSource();
        using var firstLease = registry.Register(first, "first", firstCancellation);
        using var secondLease = registry.Register(second, "second", secondCancellation);
        if (!registry.CanEnterGame(first, "A") || !registry.CanEnterGame(second, "A"))
            throw new InvalidOperationException("Test sessions were not admitted.");

        using var firstCallback = firstCancellation.Token.Register(() =>
        {
            firstLease.Dispose();
            secondLease.Dispose();
            secondCancellation.Dispose();
        });
        using var secondCallback = secondCancellation.Token.Register(() =>
        {
            firstLease.Dispose();
            secondLease.Dispose();
            firstCancellation.Dispose();
        });
        registry.DisconnectGame("A");
        if (registry.CountForGame("A") != 0)
            throw new InvalidOperationException("Completed sessions remained registered.");
        registry.DisconnectGame("A");
        Console.WriteLine("PASS maintenance disconnect tolerates another snapshotted session completing and disposing its cancellation source");
    }
}
