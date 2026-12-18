using System.Collections.Concurrent;
using System.Globalization;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminConfigurationReadTests
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-config-read-" + Guid.NewGuid().ToString("N"));
        var game = OpenTwGame.CreateDemo();
        game.ApplyConfigurationLive("1", game.GenerationSettings, game.GameplayRules, game.RefitPrices, game.UndergroundPassword);
        var games = new ConcurrentDictionary<string, OpenTwGame>();
        games[game.Key] = game;
        try
        {
            var path = Path.Combine(root, "state.json");
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(path), games);
            var store = AdminControlStore.Load(path);
            var administration = new RuntimeGameAdministration(games, saves,
                new AdminSessionRegistry((_, _, _) => Task.CompletedTask), store);
            var api = new AdminConfigurationApi(administration, store);
            var writer = Task.Run(async () =>
            {
                for (var revision = 2; revision <= 32; revision++)
                    await administration.UpdateSettingsAsync(game.Key,
                        new(revision.ToString(CultureInfo.InvariantCulture), game.GenerationSettings, game.GameplayRules),
                        CancellationToken.None);
            });
            try
            {
                do
                {
                    try
                    {
                        var document = api.Get(game.Key);
                        if (long.Parse(document.Configuration.Name, CultureInfo.InvariantCulture) < document.Revision)
                            throw new InvalidOperationException("A newer revision labeled an older configuration draft.");
                    }
                    catch (InvalidOperationException error) when (error.Message.Contains("awaiting durable recovery", StringComparison.Ordinal))
                    {
                        // An in-flight durable transaction is not a committed draft.
                    }
                    await Task.Yield();
                } while (!writer.IsCompleted);
            }
            finally { await writer; }
            var final = api.Get(game.Key);
            Check(final.Revision == 32 && final.Configuration.Name == "32" &&
                administration.List().Single().Revision == final.Revision,
                "concurrent configuration reads never attach a newer revision to an older settings capture");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
