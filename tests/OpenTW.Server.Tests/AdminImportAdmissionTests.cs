using System.Collections.Concurrent;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Server;

internal static class AdminImportAdmissionTests
{
    public static async Task RunAsync()
    {
        await CopyBounds();
        var root = Path.Combine(Path.GetTempPath(), "opentw-import-admission-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var game = OpenTwGame.CreateDemo();
            var games = new ConcurrentDictionary<string, OpenTwGame>();
            games[game.Key] = game;
            var store = AdminControlStore.Load(Path.Combine(root, "state.json"));
            await using var saves = new GameStateSaveCoordinator(new JsonGameStateStore(store.GameplayStatePath), games);
            var sessions = new AdminSessionRegistry((_, _, _) => Task.CompletedTask);
            var administration = new RuntimeGameAdministration(games, saves, sessions, store);
            await using var operations = new AdminOperationService(store, administration, sessions, saves);
            Directory.CreateDirectory(store.Path);
            try
            {
                await using var input = new MemoryStream(new byte[1024]);
                try
                {
                    await operations.EnqueueImportAsync(input, "Z", "Unadmitted import", false, null, null,
                        new(AdminOperationTiming.MaintenanceWindow, DateTimeOffset.UtcNow.AddDays(1)),
                        "review", CancellationToken.None);
                    throw new InvalidOperationException("Expected an admission storage failure.");
                }
                catch (IOException) { }
                var staging = store.GameplayStatePath + ".admin-files";
                if (Directory.Exists(staging) && Directory.EnumerateFiles(staging, "*.upload").Any())
                    throw new InvalidOperationException("A failed import admission must remove its unreferenced staged upload.");
                if (store.GetOperations().Count != 0)
                    throw new InvalidOperationException("A failed import admission must not expose an operation.");
                Console.WriteLine("PASS failed import admission removes its private staged upload");
            }
            finally { Directory.Delete(store.Path); }

            var package = OpenTwGame.CreateGenerated("B", "Package slot",
                new UniverseGenerationSettings(SectorCount: 32, Seed: 452, AlienRaces: []));
            await using var valid = new MemoryStream();
            await OpenTwGamePackageCodec.WriteAsync(valid, package);
            valid.Position = 0;
            var queued = await operations.EnqueueImportAsync(valid, null, null, false, null, null,
                new(), "review", CancellationToken.None);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (store.GetOperation(queued.Id).Status is not (AdminOperationStatus.Completed or AdminOperationStatus.Failed))
                await Task.Delay(10, timeout.Token);
            var completed = store.GetOperation(queued.Id);
            if (completed.Status != AdminOperationStatus.Completed || completed.GameKey != "B" ||
                completed.ResultGameKey != "B" || games["B"].RosterOperationId != queued.Id)
                throw new InvalidOperationException("Import did not checkpoint the key from its package: " + completed.Error);
            Console.WriteLine("PASS import without a key override records its package slot and durable outcome");
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task CopyBounds()
    {
        foreach (var length in new[] { 1023, 1024, 8192 })
        {
            var payload = Enumerable.Range(0, length).Select(index => (byte)index).ToArray();
            await using var input = new ChunkedInput(payload);
            await using var output = new MemoryStream();
            try
            {
                await AdminOperationService.CopyImportAsync(input, output, 1024, CancellationToken.None);
                if (length > 1024) throw new InvalidOperationException("Oversized streamed import must be rejected.");
                if (!payload.SequenceEqual(output.ToArray())) throw new InvalidOperationException("Bounded copy changed a valid import.");
            }
            catch (InvalidDataException) when (length > 1024)
            {
                if (input.BytesRead > 1025 || output.Length > 1024)
                    throw new InvalidOperationException("Oversized imports must stop at the limit plus one detection byte.");
            }
        }
        Console.WriteLine("PASS streamed import copying enforces exact byte bounds without seeking or reading the remaining upload");
    }

    private sealed class ChunkedInput(byte[] bytes) : MemoryStream(bytes)
    {
        public long BytesRead { get; private set; }
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = base.ReadAsync(buffer[..Math.Min(17, buffer.Length)], cancellationToken);
            if (!read.IsCompletedSuccessfully) throw new InvalidOperationException("Fixture read must complete synchronously.");
            BytesRead += read.Result;
            return read;
        }
    }
}
