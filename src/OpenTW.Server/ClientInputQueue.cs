using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using OpenTW.Protocol;

namespace OpenTW.Server;

internal sealed class ClientInputQueue : IAsyncDisposable
{
    private const int BufferSize = 16 * 1024;
    private readonly Channel<ClientInputChunk> _chunks = Channel.CreateBounded<ClientInputChunk>(
        new BoundedChannelOptions(32)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait
        });
    private readonly CancellationTokenSource _cancellation;
    private readonly Task _readerTask;
    private readonly CrawlerSessionTrace? _trace;
    private readonly ConcurrentQueue<ClientInputChunk> _pendingChunks = new();
    private readonly SemaphoreSlim _pendingInputSignal = new(0, 1);
    private long _discardReceivedThroughTimestamp;

    public ClientInputQueue(Stream stream, CancellationToken cancellationToken, CrawlerSessionTrace? trace = null)
    {
        _trace = trace;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _readerTask = ReadAsync(stream, _cancellation.Token);
    }

    public byte? NextPendingInput
    {
        get
        {
            foreach (var chunk in _pendingChunks)
            {
                if (chunk.ReceivedTimestamp <= Volatile.Read(ref _discardReceivedThroughTimestamp))
                {
                    continue;
                }

                if (PendingDisplayAbort.TryGetFirstClientInput(
                    chunk.Buffer.AsSpan(chunk.Offset, chunk.RemainingCount),
                    out var value))
                {
                    return value;
                }
            }

            return null;
        }
    }

    public bool HasPendingGameplayInput(
        ReadOnlySpan<byte> currentInput,
        bool ignoreLeadingTerminator)
    {
        var probe = new PendingGameplayInputProbe(ignoreLeadingTerminator);
        if (probe.ContainsInput(currentInput))
        {
            return true;
        }

        foreach (var chunk in _pendingChunks)
        {
            if (chunk.ReceivedTimestamp <= Volatile.Read(ref _discardReceivedThroughTimestamp))
            {
                continue;
            }

            if (probe.ContainsInput(chunk.Buffer.AsSpan(chunk.Offset, chunk.RemainingCount)))
            {
                return true;
            }
        }

        return false;
    }

    public async ValueTask<ConsumedClientInput?> WaitAndConsumeInputAsync(
        TimeSpan timeout,
        bool abortOnAllKeys,
        CancellationToken cancellationToken)
    {
        var deadline = Stopwatch.GetTimestamp() +
            (long)Math.Ceiling(timeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            if (TryConsumeNextPendingAbortInput(
                abortOnAllKeys,
                out var consumed,
                out var hasPendingNonAbortInput))
            {
                return consumed;
            }

            var remaining = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadline);
            if (remaining <= TimeSpan.Zero)
            {
                return null;
            }

            if (hasPendingNonAbortInput)
            {
                await Task.Delay(remaining, cancellationToken);
                return null;
            }

            if (
                !await _pendingInputSignal.WaitAsync(remaining, cancellationToken))
            {
                return null;
            }
        }
    }

    private bool TryConsumeNextPendingAbortInput(
        bool abortOnAllKeys,
        out ConsumedClientInput consumed,
        out bool hasPendingNonAbortInput)
    {
        foreach (var chunk in _pendingChunks)
        {
            if (chunk.ReceivedTimestamp <= Volatile.Read(ref _discardReceivedThroughTimestamp) ||
                chunk.RemainingCount == 0)
            {
                continue;
            }

            if (!PendingDisplayAbort.TryGetFirstClientInputIndex(
                chunk.Buffer.AsSpan(chunk.Offset, chunk.RemainingCount),
                out var relativeIndex,
                out var value))
            {
                continue;
            }

            if (!PendingDisplayAbort.IsAbortKey(abortOnAllKeys, value))
            {
                consumed = default;
                hasPendingNonAbortInput = true;
                return false;
            }

            chunk.Advance(relativeIndex + 1);
            _trace?.Record("input.abortConsumed", new { value, count = relativeIndex + 1 });
            consumed = new ConsumedClientInput(value, chunk.ReceivedTimestamp);
            hasPendingNonAbortInput = false;
            return true;
        }

        consumed = default;
        hasPendingNonAbortInput = false;
        return false;
    }

    public void DiscardReceivedThrough(long timestamp)
    {
        _trace?.Record("input.discardQueuedThrough", new { timestamp });
        long current;
        do
        {
            current = Volatile.Read(ref _discardReceivedThroughTimestamp);
            if (timestamp <= current)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(
            ref _discardReceivedThroughTimestamp,
            timestamp,
            current) != current);
    }

    public async IAsyncEnumerable<ClientInputChunk> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var chunk in _chunks.Reader.ReadAllAsync(cancellationToken))
        {
            _pendingChunks.TryDequeue(out _);
            if (chunk.ReceivedTimestamp <= Volatile.Read(ref _discardReceivedThroughTimestamp))
            {
                _trace?.Record("input.discardQueued", new { count = chunk.RemainingCount });
                chunk.Dispose();
                continue;
            }

            if (chunk.RemainingCount == 0)
            {
                chunk.Dispose();
                continue;
            }

            yield return chunk;
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cancellation.Cancel();
        try
        {
            await _readerTask;
        }
        catch (OperationCanceledException)
        {
            // Normal session shutdown.
        }

        while (_chunks.Reader.TryRead(out var chunk))
        {
            chunk.Dispose();
        }

        _pendingChunks.Clear();

        _cancellation.Dispose();
        _pendingInputSignal.Dispose();
    }

    private async Task ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        Exception? completionError = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
                var queued = false;
                try
                {
                    var count = await stream.ReadAsync(
                        buffer.AsMemory(0, BufferSize),
                        cancellationToken);
                    if (count == 0)
                    {
                        break;
                    }

                    var chunk = new ClientInputChunk(buffer, count);
                    // Reserve channel capacity before exposing the pooled buffer.
                    // This is the only writer; no await separates publication
                    // into the pending index from transfer to the channel.
                    if (!await _chunks.Writer.WaitToWriteAsync(cancellationToken))
                    {
                        break;
                    }
                    _pendingChunks.Enqueue(chunk);
                    if (!_chunks.Writer.TryWrite(chunk))
                    {
                        throw new InvalidOperationException("Reserved input capacity was unavailable.");
                    }
                    queued = true;
                    if (_pendingInputSignal.CurrentCount == 0)
                    {
                        _pendingInputSignal.Release();
                    }
                }
                finally
                {
                    if (!queued)
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or OperationCanceledException)
        {
            completionError = cancellationToken.IsCancellationRequested ? null : exception;
        }
        finally
        {
            _chunks.Writer.TryComplete(completionError);
        }
    }
}

internal sealed class PendingGameplayInputProbe
{
    private bool _ignoreLeadingTerminator;
    private bool _ignoreLineFeedAfterCarriageReturn;

    public PendingGameplayInputProbe(bool ignoreLeadingTerminator)
    {
        _ignoreLeadingTerminator = ignoreLeadingTerminator;
    }

    public bool ContainsInput(ReadOnlySpan<byte> input)
    {
        while (PendingDisplayAbort.TryGetFirstClientInputIndex(
            input,
            out var inputIndex,
            out var value))
        {
            input = input[(inputIndex + 1)..];
            if (_ignoreLeadingTerminator && value is (byte)'\r' or (byte)'\n')
            {
                _ignoreLeadingTerminator = false;
                _ignoreLineFeedAfterCarriageReturn = value == (byte)'\r';
                continue;
            }

            _ignoreLeadingTerminator = false;
            if (_ignoreLineFeedAfterCarriageReturn && value == (byte)'\n')
            {
                _ignoreLineFeedAfterCarriageReturn = false;
                continue;
            }

            return true;
        }

        return false;
    }
}

internal sealed class ClientInputChunk : IDisposable
{
    private byte[]? _buffer;

    public ClientInputChunk(byte[] buffer, int count)
    {
        _buffer = buffer;
        Count = count;
        ReceivedTimestamp = Stopwatch.GetTimestamp();
    }

    public byte[] Buffer => _buffer ?? throw new ObjectDisposedException(nameof(ClientInputChunk));

    public int Count { get; }

    public int Offset { get; private set; }

    public int RemainingCount => Count - Offset;

    public long ReceivedTimestamp { get; }

    public void Advance(int count)
    {
        if (count < 0 || count > RemainingCount)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        Offset += count;
    }

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

internal readonly record struct ConsumedClientInput(byte Value, long ReceivedTimestamp);
