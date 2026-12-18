using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminLiveEditOwnershipTests
{
    public static async Task RunAsync()
    {
        foreach (var replaceCallerValue in new[] { false, true })
        {
            var root = Path.Combine(Path.GetTempPath(), "opentw-live-edit-ownership-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var game = OpenTwGame.CreateDemo();
                var player = game.Join("Owned Live Edit");
                var games = new ConcurrentDictionary<string, OpenTwGame>();
                games[game.Key] = game;
                var store = AdminControlStore.Load(Path.Combine(root, "state.json"));
                await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(store.GameplayStatePath), games);
                var administration = new RuntimeGameAdministration(games, saves,
                    new AdminSessionRegistry((_, _, _) => Task.CompletedTask), store);
                var gate = (SemaphoreSlim)typeof(RuntimeGameAdministration).GetField("_mutationLock", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(administration)!;
                using var document = JsonDocument.Parse("1234");
                var changes = new Dictionary<string, JsonElement> { ["Credits"] = document.RootElement };
                var original = game.ReadLiveRecord("players", player.Id.ToString());
                await gate.WaitAsync();
                Task<OpenTwLiveRecord> edit;
                try
                {
                    edit = administration.EditLiveRecordAsync(game.Key, "players", player.Id.ToString(),
                        original.Version, new(changes), "review", CancellationToken.None);
                    if (replaceCallerValue) changes["Credits"] = JsonSerializer.SerializeToElement(9876);
                    document.Dispose();
                }
                finally { gate.Release(); }
                var result = await edit;
                if (player.Credits != 1234 || Convert.ToInt64(result.Values["Credits"]) != 1234)
                    throw new InvalidOperationException("Live edit must own the submitted values before waiting for its mutation lock.");
                Console.WriteLine("PASS live edit owns caller dictionaries and JSON values before asynchronous admission");
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
