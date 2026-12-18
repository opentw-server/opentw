using System.Diagnostics;
using OpenTW.Server;

await OrderLatencyAndScope();
await BoundedBackpressure();
await BandwidthAndFrameBounds();
await CancellationAndFailure();
await InputCancellationWhileFull();

static async Task InputCancellationWhileFull()
{
    using var cancellation = new CancellationTokenSource();
    using var source = new InputChunkStream();
    await using var input = new ClientInputQueue(source, cancellation.Token);
    Check(source.Reads == 33, "input reader stops after bounded backlog and one in-flight read");
    cancellation.Cancel();
    var received = 0;
    var acceptedBuffersValid = true;
    await foreach (var chunk in input.ReadAllAsync(CancellationToken.None))
    {
        using (chunk)
        {
            acceptedBuffersValid &= chunk.RemainingCount == 1 && chunk.Buffer[0] == (byte)'a';
            received++;
        }
    }
    Check(acceptedBuffersValid, "accepted input buffers remain valid until consumed");
    Check(received == 32, "cancellation does not publish the unaccepted read");
    Check(input.NextPendingInput is null && !input.HasPendingGameplayInput([], false),
        "pending input never references a buffer returned during cancellation");
}

static async Task OrderLatencyAndScope()
{
    using var wire = new SemaphoreSlim(1, 1);
    var frames = new List<(byte[] Bytes, string? Scope, long At)>();
    var scope = "A";
    var started = Stopwatch.GetTimestamp();
    await using var output = new ClientOutputQueue((bytes, capturedScope, _) =>
    {
        frames.Add((bytes.ToArray(), capturedScope, Stopwatch.GetTimestamp()));
        return ValueTask.CompletedTask;
    }, () => scope, wire, CancellationToken.None);
    var first = new byte[] { 1, 2, 3 };
    var queued = output.EnqueueAsync(first, 100, 1_048_576, started, CancellationToken.None);
    Check(queued.IsCompletedSuccessfully, "enqueue does not wait for simulated delivery");
    await queued;
    first[0] = 99;
    scope = "B";
    await output.EnqueueAsync(new byte[] { 4 }, 0, 1_048_576, Stopwatch.GetTimestamp(), CancellationToken.None);
    var flushed = output.FlushAsync(CancellationToken.None);
    Check(!flushed.IsCompleted, "flush waits for actual delivery");
    await flushed.WaitAsync(TimeSpan.FromSeconds(3));
    Check(frames.SelectMany(frame => frame.Bytes).SequenceEqual(new byte[] { 1, 2, 3, 4 }),
        "output owns bytes and preserves FIFO across latency changes");
    Check(frames[0].Scope == "A" && frames[1].Scope == "B", "queued bytes retain original game scope");
    Check(Stopwatch.GetElapsedTime(started, frames[0].At).TotalMilliseconds >= 80,
        "configured outbound latency still delays delivery");
}

static async Task BoundedBackpressure()
{
    using var wire = new SemaphoreSlim(1, 1);
    var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var values = new List<byte>();
    await using var output = new ClientOutputQueue(async (bytes, _, token) =>
    {
        entered.TrySetResult();
        await release.Task.WaitAsync(token);
        values.Add(bytes.Span[0]);
    }, () => null, wire, CancellationToken.None, capacity: 2);
    await Send(1);
    await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
    await Send(2);
    await Send(3);
    var pressure = Send(4).AsTask();
    Check(!pressure.IsCompleted, "bounded backlog applies backpressure to a slow connection");
    release.SetResult();
    await pressure.WaitAsync(TimeSpan.FromSeconds(3));
    await output.FlushAsync(CancellationToken.None);
    Check(values.SequenceEqual(new byte[] { 1, 2, 3, 4 }), "backpressure neither drops nor reorders frames");

    ValueTask Send(byte value) => output.EnqueueAsync(new byte[] { value }, 0, 1_048_576,
        Stopwatch.GetTimestamp(), CancellationToken.None);
}

static async Task BandwidthAndFrameBounds()
{
    using var wire = new SemaphoreSlim(1, 1);
    var written = new List<(int Length, long At)>();
    await using var output = new ClientOutputQueue((bytes, _, _) =>
    {
        written.Add((bytes.Length, Stopwatch.GetTimestamp()));
        return ValueTask.CompletedTask;
    }, () => null, wire, CancellationToken.None);
    await output.EnqueueAsync(new byte[100], 0, 8_000, Stopwatch.GetTimestamp(), CancellationToken.None);
    await output.EnqueueAsync(new byte[100], 0, 8_000, Stopwatch.GetTimestamp(), CancellationToken.None);
    await output.FlushAsync(CancellationToken.None);
    Check(Stopwatch.GetElapsedTime(written[0].At, written[1].At).TotalMilliseconds >= 100,
        "bandwidth still paces writes on the delivery worker");
    written.Clear();
    await output.EnqueueAsync(new byte[20_000], 0, 1_048_576, Stopwatch.GetTimestamp(), CancellationToken.None);
    await output.FlushAsync(CancellationToken.None);
    Check(written.Sum(frame => frame.Length) == 20_000 && written.All(frame => frame.Length <= 8192),
        "large responses are split into bounded frames without data loss");
}

static async Task CancellationAndFailure()
{
    using var wire = new SemaphoreSlim(1, 1);
    using var cancellation = new CancellationTokenSource();
    await using (var output = new ClientOutputQueue(async (_, _, token) =>
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token);
    }, () => null, wire, cancellation.Token))
    {
        await output.EnqueueAsync(new byte[] { 1 }, 0, 1_048_576, Stopwatch.GetTimestamp(), CancellationToken.None);
        var pending = output.FlushAsync(CancellationToken.None);
        cancellation.Cancel();
        await MustCancel(pending);
        Check(true, "disconnect cancellation releases pending flush");
    }

    var failure = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
    await using (var output = new ClientOutputQueue((_, _, _) => ValueTask.FromException(new IOException("disconnected")),
        () => null, wire, CancellationToken.None, error => failure.TrySetResult(error)))
    {
        await output.EnqueueAsync(new byte[] { 1 }, 0, 1_048_576, Stopwatch.GetTimestamp(), CancellationToken.None);
        Check(await failure.Task.WaitAsync(TimeSpan.FromSeconds(3)) is IOException,
            "socket write failure is observed and stops the worker");
        await MustCancel(output.FlushAsync(CancellationToken.None));
        Check(true, "failed writer does not strand producers or flush waiters");
    }
}

static async Task MustCancel(Task task)
{
    try
    {
        await task.WaitAsync(TimeSpan.FromSeconds(3));
        throw new Exception("Expected cancellation.");
    }
    catch (OperationCanceledException) { }
}

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

sealed class InputChunkStream : Stream
{
    public int Reads { get; private set; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Reads++;
        buffer.Span[0] = (byte)'a';
        return ValueTask.FromResult(1);
    }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
