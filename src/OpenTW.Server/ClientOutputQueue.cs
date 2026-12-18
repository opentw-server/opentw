using System.Diagnostics;
using System.Threading.Channels;
using OpenTW.Core;

namespace OpenTW.Server;

// Network emulation paces delivery, not execution of already-received commands.
internal sealed class ClientOutputQueue : IAsyncDisposable
{
    private const int FrameSize = 8192;
    private readonly Channel<Frame> _frames;
    private readonly Func<ReadOnlyMemory<byte>, string?, CancellationToken, ValueTask> _write;
    private readonly Func<string?> _getScope;
    private readonly SemaphoreSlim _wireLock;
    private readonly SemaphoreSlim _enqueueLock = new(1, 1);
    private readonly CancellationTokenSource _cancellation;
    private readonly CancellationToken _clientToken;
    private readonly Task _pump;
    private readonly Action<Exception>? _onFailure;

    public ClientOutputQueue(
        Func<ReadOnlyMemory<byte>, string?, CancellationToken, ValueTask> write,
        Func<string?> getScope,
        SemaphoreSlim wireLock,
        CancellationToken cancellationToken,
        Action<Exception>? onFailure = null,
        int capacity = 128)
    {
        _write = write;
        _getScope = getScope;
        _wireLock = wireLock;
        _onFailure = onFailure;
        _clientToken = cancellationToken;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _frames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
            FullMode = BoundedChannelFullMode.Wait
        });
        _pump = PumpAsync(_cancellation.Token);
    }

    public async ValueTask EnqueueAsync(
        ReadOnlyMemory<byte> bytes,
        int latencyMilliseconds,
        int bandwidthBitsPerSecond,
        long generatedTimestamp,
        CancellationToken cancellationToken)
    {
        if (bytes.IsEmpty) return;
        var readyAt = generatedTimestamp + (long)Math.Ceiling(
            Math.Max(0, latencyMilliseconds) * Stopwatch.Frequency / 1000d);
        using var linked = LinkOperationCancellation(cancellationToken);
        var operationToken = linked?.Token ?? _cancellation.Token;
        await _enqueueLock.WaitAsync(operationToken);
        try
        {
            var scope = _getScope();
            while (!bytes.IsEmpty)
            {
                var count = Math.Min(bytes.Length, FrameSize);
                // Own queued bytes, including callers that reuse their input buffer.
                var frame = new Frame(bytes[..count].ToArray(), scope, readyAt, bandwidthBitsPerSecond);
                await _frames.Writer.WriteAsync(frame, operationToken);
                bytes = bytes[count..];
            }
        }
        catch (ChannelClosedException error)
        {
            throw new IOException("The client output queue is closed.", error.InnerException ?? error);
        }
        finally
        {
            _enqueueLock.Release();
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        using var linked = LinkOperationCancellation(cancellationToken);
        var operationToken = linked?.Token ?? _cancellation.Token;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await _enqueueLock.WaitAsync(operationToken);
        try
        {
            await _frames.Writer.WriteAsync(new Frame([], null, 0, 0, completion), operationToken);
        }
        finally
        {
            _enqueueLock.Release();
        }
        await completion.Task.WaitAsync(operationToken);
    }

    private CancellationTokenSource? LinkOperationCancellation(CancellationToken cancellationToken) =>
        cancellationToken.CanBeCanceled && cancellationToken != _clientToken
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cancellation.Token)
            : null;

    private async Task PumpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var frame in _frames.Reader.ReadAllAsync(cancellationToken))
            {
                if (frame.Completion is { } completion)
                {
                    completion.TrySetResult();
                    continue;
                }

                var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), frame.ReadyAt);
                if (remaining > TimeSpan.Zero) await Task.Delay(remaining, cancellationToken);
                await _wireLock.WaitAsync(cancellationToken);
                try
                {
                    await _write(frame.Bytes, frame.Scope, cancellationToken);
                }
                finally
                {
                    _wireLock.Release();
                }

                var transmission = ConnectionEmulationMath.GetTransmissionMilliseconds(
                    frame.Bytes.Length, frame.BandwidthBitsPerSecond);
                if (transmission > 0)
                    await Task.Delay(TimeSpan.FromMilliseconds(transmission), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            _frames.Writer.TryComplete(error);
            _cancellation.Cancel();
            _onFailure?.Invoke(error);
        }
        finally
        {
            _frames.Writer.TryComplete();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _frames.Writer.TryComplete();
        _cancellation.Cancel();
        await _pump;
        _cancellation.Dispose();
        _enqueueLock.Dispose();
    }

    private readonly record struct Frame(
        byte[] Bytes,
        string? Scope,
        long ReadyAt,
        int BandwidthBitsPerSecond,
        TaskCompletionSource? Completion = null);
}
