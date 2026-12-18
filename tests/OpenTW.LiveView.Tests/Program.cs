using OpenTW.Server;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var output = new AdminSessionOutput();
output.Append(null, "secret"u8);
output.SetGame("A");
Check(output.Read("A", 0)!.Frames.Count == 0, "pre-login output excluded");
var bytes = new byte[] { 27, 91, 51, 49, 109, 218, 196, 191, 255, 255 };
output.Append("A", bytes);
bytes[0] = 0;
var replay = output.Read("A", 0)!;
Check(Convert.FromBase64String(replay.Frames[0].Data)[0] == 27, "immutable exact binary replay");
Check(output.Read("A", replay.Sequence)!.Frames.Count == 0, "sequence cursor does not duplicate output");
Check(output.Read("B", 0) is null, "cross-game replay denied");
output.SetGame("B");
output.Append("A", "stale write"u8);
Check(output.Read("B", 0)!.Frames.Count == 0, "scope switch clears replay and rejects stale writes");
output.Append("B", new byte[300 * 1024]);
replay = output.Read("B", 0)!;
Check(replay.Truncated && replay.Frames.Sum(f => Convert.FromBase64String(f.Data).Length) <= 256 * 1024,
    "slow observer replay bounded to 256 KiB");
output.SetGame("C");
for (var i = 0; i < 600; i++) output.Append("C", "x"u8);
Check(output.Read("C", 0) is { Truncated: true, Frames.Count: 512 }, "tiny writes bounded to 512 frames");

using var inner = new MemoryStream();
string? scope = "A";
var observed = new List<(string? Scope, byte[] Bytes)>();
using var stream = new ObservedSessionStream(inner, () => scope, (key, data) => observed.Add((key, data.ToArray())));
stream.Write([1, 2, 3], 0, 3);
await stream.WriteAsync(new byte[] { 4, 5 }.AsMemory());
Check(inner.ToArray().SequenceEqual(observed.SelectMany(frame => frame.Bytes)), "successful sync and async output mirrored exactly");
inner.Position = 0;
await stream.ReadExactlyAsync(new byte[5].AsMemory());
Check(observed.Count == 2, "inbound reads never observed");
using var failing = new ObservedSessionStream(new FailingStream(), () => "A", (_, _) => throw new Exception("must not observe failed write"));
try { await failing.WriteAsync(new byte[] { 1 }.AsMemory()); throw new Exception("expected write failure"); }
catch (IOException) { Console.WriteLine("PASS failed socket writes not observed"); }
using var deferred = new DeferredStream();
using var delayed = new ObservedSessionStream(deferred, () => scope, (key, data) => observed.Add((key, data.ToArray())));
var pending = delayed.WriteAsync(new byte[] { 6 }.AsMemory());
scope = "B";
deferred.Complete.SetResult();
await pending;
Check(observed[^1].Scope == "A", "async output retains original game scope");

sealed class FailingStream : MemoryStream
{
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new IOException("disconnected"));
}
sealed class DeferredStream : MemoryStream
{
    public TaskCompletionSource Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Complete.Task;
        await base.WriteAsync(buffer, cancellationToken);
    }
}
