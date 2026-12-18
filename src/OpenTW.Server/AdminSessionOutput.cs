namespace OpenTW.Server;

internal sealed record AdminOutputFrame(long Sequence, string Data);
internal sealed record AdminOutputBatch(long Sequence, bool Truncated, IReadOnlyList<AdminOutputFrame> Frames);

// In-memory output only. Never waits for observers or writes transcripts to disk.
internal sealed class AdminSessionOutput
{
    private const int MaximumBytes = 256 * 1024;
    private const int MaximumFrames = 512;
    private readonly object _gate = new();
    private readonly Queue<(long Sequence, byte[] Bytes)> _frames = new();
    private string? _gameKey;
    private int _bytes;
    private long _sequence;

    public void SetGame(string? key)
    {
        lock (_gate)
        {
            if (string.Equals(key, _gameKey, StringComparison.OrdinalIgnoreCase)) return;
            _gameKey = key;
            _frames.Clear();
            _bytes = 0;
            _sequence = 0;
        }
    }

    public void Append(string? key, ReadOnlySpan<byte> bytes)
    {
        lock (_gate)
        {
            // No account login, lobby or pending-game-password traffic.
            if (key is null || !string.Equals(key, _gameKey, StringComparison.OrdinalIgnoreCase)) return;
            while (!bytes.IsEmpty)
            {
                var count = Math.Min(bytes.Length, 8192);
                var copy = bytes[..count].ToArray();
                _frames.Enqueue((++_sequence, copy));
                _bytes += count;
                bytes = bytes[count..];
                while (_bytes > MaximumBytes || _frames.Count > MaximumFrames)
                    _bytes -= _frames.Dequeue().Bytes.Length;
            }
        }
    }

    public AdminOutputBatch? Read(string key, long after)
    {
        (long Sequence, byte[] Bytes)[] frames;
        long sequence;
        bool truncated;
        lock (_gate)
        {
            if (!string.Equals(key, _gameKey, StringComparison.OrdinalIgnoreCase)) return null;
            sequence = _sequence;
            truncated = _frames.TryPeek(out var first) && after < first.Sequence - 1;
            frames = _frames.Where(frame => frame.Sequence > after).ToArray();
        }
        // Encoding for a slow observer happens outside the gameplay writer's lock.
        return new AdminOutputBatch(sequence, truncated, frames
            .Select(frame => new AdminOutputFrame(frame.Sequence, Convert.ToBase64String(frame.Bytes))).ToArray());
    }
}

// Tap the final rendered bytes after successful socket writes, including async
// notifications and server echoes. The observer has no access to inbound input.
internal sealed class ObservedSessionStream(Stream inner, Func<string?> getScope,
    Action<string?, ReadOnlyMemory<byte>> observe) : Stream
{
    public override bool CanRead => inner.CanRead;
    public override bool CanWrite => inner.CanWrite;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) => inner.ReadAsync(buffer, token);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => inner.ReadAsync(buffer, offset, count, token);
    public override void Write(byte[] buffer, int offset, int count)
    {
        var scope = getScope();
        inner.Write(buffer, offset, count);
        observe(scope, buffer.AsMemory(offset, count));
    }
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
    {
        var scope = getScope();
        await WriteScopedAsync(buffer, scope, token);
    }
    public async ValueTask WriteScopedAsync(ReadOnlyMemory<byte> buffer, string? scope, CancellationToken token = default)
    {
        await inner.WriteAsync(buffer, token);
        observe(scope, buffer);
    }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token) => WriteAsync(buffer.AsMemory(offset, count), token).AsTask();
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken token) => inner.FlushAsync(token);
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    // The caller owns and disposes the underlying network stream.
}
