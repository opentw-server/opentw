using System.Collections.Concurrent;
using System.Text.Json;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminEventStreamTests
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-event-order-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            var statePath = Path.Combine(root, "state.json");
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(statePath), games);
            var store = AdminControlStore.Load(statePath);
            var administration = new RuntimeGameAdministration(games, saves,
                new AdminSessionRegistry((_, _, _) => Task.CompletedTask), store);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await using var reader = administration.Subscribe(0, timeout.Token).GetAsyncEnumerator();
            var firstRead = reader.MoveNextAsync().AsTask();
            var first = await store.RecordEventAsync("first", null, 0, null);
            var second = await store.RecordEventAsync("second", null, 0, null);
            administration.Publish(second);
            Check(await firstRead && reader.Current.Sequence == first.Sequence,
                "administration stream delivers durable events in order when publishers run out of order");
            Check(await reader.MoveNextAsync() && reader.Current.Sequence == second.Sequence,
                "administration stream does not skip an earlier commit's successor");
            administration.Publish(first);
            var thirdRead = reader.MoveNextAsync().AsTask();
            var third = await store.RecordEventAsync("third", null, 0, null);
            administration.Publish(third);
            Check(await thirdRead && reader.Current.Sequence == third.Sequence,
                "late administration publications cannot duplicate an already delivered event");
            for (var index = 0; index < 150; index++)
            {
                var item = await store.RecordEventAsync("burst", null, 0, null);
                administration.Publish(item);
            }
            for (var index = 1; index <= 150; index++)
                if (!await reader.MoveNextAsync() || reader.Current.Sequence != third.Sequence + index)
                    throw new InvalidOperationException("Slow administration stream lost burst event " + index);
            Check(true, "slow administration stream retains all 150 events beyond its wake buffer capacity");
            var gapPath = Path.Combine(root, "gap.json");
            await File.WriteAllTextAsync(gapPath + ".admin.json", JsonSerializer.Serialize(new AdminControlSnapshot(
                AdminControlStore.CurrentSchemaVersion, 4, new Dictionary<string, long>(), [],
                new[] { third with { Id = "3", Sequence = 3 }, third with { Id = "4", Sequence = 4 } }, [])));
            var gapAdministration = new RuntimeGameAdministration(games, saves,
                new AdminSessionRegistry((_, _, _) => Task.CompletedTask), AdminControlStore.Load(gapPath));
            await using var gapReader = gapAdministration.Subscribe(1, timeout.Token).GetAsyncEnumerator();
            Check(await gapReader.MoveNextAsync() && gapReader.Current.Type == "stream.gap" &&
                gapReader.Current.Sequence == 2 && gapReader.Current.Payload.GetProperty("oldestAvailableSequence").GetInt64() == 3,
                "expired administration event history explicitly requests a client refresh");
            Check(await gapReader.MoveNextAsync() && gapReader.Current.Sequence == 3 &&
                await gapReader.MoveNextAsync() && gapReader.Current.Sequence == 4,
                "administration event replay continues in order after a retention gap");
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
