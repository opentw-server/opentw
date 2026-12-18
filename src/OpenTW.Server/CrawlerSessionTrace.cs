using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace OpenTW.Server;

internal sealed record CrawlerTraceOptions(long PartBytes, int RetainedParts, long DirectoryBytes, int DirectoryFiles)
{
    public static CrawlerTraceOptions Default { get; } = new(16 * 1024 * 1024, 4, 256 * 1024 * 1024, 256);
}

// Opt-in, per-peer packet and state capture. Never enabled by a client command.
internal sealed class CrawlerSessionTrace : IDisposable
{
    private static readonly object RetentionGate = new();
    private static readonly SemaphoreSlim Slots = new(4, 4);
    private static readonly Dictionary<string, long> ActiveParts = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> MetadataFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "count", "Submit", "WasImmediateCommand", "Disconnect", "DiscardPendingInput", "PreserveNextTerminator",
        "durationMs", "elements", "ActionDelayMilliseconds", "actionDelayInterruptedByBufferedInput", "delivery",
        "QueuedBytes", "ActionDelayInterrupted", "ConsumedInputTimestamp", "type", "reason", "timestamp",
        "serverType", "basicCrawlerMenuPresentation", "processId", "peer", "inputContextBefore", "redacted"
    };
    private readonly object _gate = new();
    private readonly string _prefix;
    private readonly string _directory;
    private readonly CrawlerTraceOptions _options;
    private readonly long _started = Stopwatch.GetTimestamp();
    private StreamWriter? _writer;
    private int _part;
    private long _sequence;
    private long _bytes;
    private bool _disabled;
    private bool _disposed;
    private string? _activePath;

    internal CrawlerSessionTrace(string directory, IPEndPoint peer, CrawlerTraceOptions? options = null)
    {
        _options = options ?? CrawlerTraceOptions.Default;
        if (_options.PartBytes < 512 || _options.RetainedParts < 1 ||
            _options.DirectoryBytes < _options.PartBytes || _options.DirectoryFiles < 1)
            throw new ArgumentOutOfRangeException(nameof(options));
        _directory = Path.GetFullPath(directory);
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(_directory);
        else
        {
            Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            if ((File.GetUnixFileMode(_directory) & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                throw new UnauthorizedAccessException("Crawler trace directory must be private (0700).");
        }
        if (!Slots.Wait(0)) throw new IOException("Crawler trace concurrency limit reached.");
        _prefix = Path.Combine(_directory, $"crawler-{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}");
        try { OpenPart(); }
        catch { Slots.Release(); throw; }
        Record("connected", new { peer = peer.ToString(), processId = Environment.ProcessId });
    }

    public Func<object?>? Context { get; set; }
    public Func<bool>? CaptureContent { get; set; }

    public static bool Matches(IPAddress? address, string? configuredAddresses)
    {
        if (address is null || string.IsNullOrWhiteSpace(configuredAddresses)) return false;
        address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        foreach (var item in configuredAddresses.Split(
                     [',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (IPAddress.TryParse(item, out var candidate) &&
                address.Equals(candidate.IsIPv4MappedToIPv6 ? candidate.MapToIPv4() : candidate)) return true;
        }
        return false;
    }

    public static CrawlerSessionTrace? TryCreate(EndPoint? remote)
    {
        if (remote is not IPEndPoint peer ||
            !Matches(peer.Address, Environment.GetEnvironmentVariable("OPENTW_CRAWLER_TRACE_IPS"))) return null;
        var directory = Environment.GetEnvironmentVariable("OPENTW_CRAWLER_TRACE_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.Error.WriteLine("Crawler trace requested but OPENTW_CRAWLER_TRACE_DIR is not set.");
            return null;
        }
        try { return new CrawlerSessionTrace(directory, peer); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Unable to start crawler trace: {error.Message}");
            return null;
        }
    }

    public NetworkStream OpenStream(TcpClient client) => new TracedNetworkStream(client.Client, this);

    public void Wire(string direction, ReadOnlySpan<byte> bytes)
    {
        // Reads can contain later password input before the session has processed
        // earlier bytes in the same TCP packet. Never retain inbound packet data.
        if (direction == "wire.received" || !CanCaptureContent())
        {
            Record(direction, new { count = bytes.Length, redacted = true });
            return;
        }
        Record(direction, new { count = bytes.Length, base64 = Convert.ToBase64String(bytes), latin1 = Encoding.Latin1.GetString(bytes) });
    }

    public void Record(string kind, object? data = null)
    {
        lock (_gate)
        {
            if (_disabled) return;
            try
            {
                object? safeData = data;
                if (!CanCaptureContent() && data is not null)
                {
                    var element = JsonSerializer.SerializeToElement(data);
                    var fields = element.ValueKind == JsonValueKind.Object
                        ? element.EnumerateObject().Where(field => MetadataFields.Contains(field.Name))
                            .ToDictionary(field => field.Name, field => (object?)field.Value)
                        : new Dictionary<string, object?>();
                    fields["redacted"] = true;
                    safeData = fields;
                }
                var line = JsonSerializer.Serialize(new
                {
                    sequence = ++_sequence,
                    utc = DateTimeOffset.UtcNow,
                    timestamp = Stopwatch.GetTimestamp(),
                    elapsedMs = Stopwatch.GetElapsedTime(_started).TotalMilliseconds,
                    kind,
                    context = Context?.Invoke(),
                    data = safeData
                });
                var size = Encoding.UTF8.GetByteCount(line) + Encoding.UTF8.GetByteCount(Environment.NewLine);
                if (size > _options.PartBytes) return;
                if (_bytes + size > _options.PartBytes) OpenPart();
                _writer!.WriteLine(line);
                _writer.Flush();
                _bytes += size;
            }
            catch (Exception error)
            {
                // Diagnostic disk failures must not disconnect a player/crawler.
                _disabled = true;
                Console.Error.WriteLine($"Crawler trace disabled after write failure: {error.Message}");
            }
        }
    }

    private bool CanCaptureContent()
    {
        try { return CaptureContent?.Invoke() == true; }
        catch { return false; }
    }

    private void OpenPart()
    {
        lock (RetentionGate)
        {
            _writer?.Dispose();
            if (_activePath is not null) ActiveParts.Remove(_activePath);
            if (_part >= _options.RetainedParts)
                File.Delete($"{_prefix}-{_part - _options.RetainedParts + 1:D3}.jsonl");
            var files = new DirectoryInfo(_directory).GetFiles("crawler-*.jsonl")
                .OrderBy(file => file.LastWriteTimeUtc).ToList();
            var reserved = ActiveParts.Where(part => Path.GetDirectoryName(part.Key) == _directory).Sum(part => part.Value);
            var closedBytes = files.Where(file => !ActiveParts.ContainsKey(file.FullName)).Sum(file => file.Length);
            var count = files.Count;
            foreach (var file in files.Where(file => !ActiveParts.ContainsKey(file.FullName)))
            {
                if (file.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-7) &&
                    closedBytes + reserved + _options.PartBytes <= _options.DirectoryBytes && count + 1 <= _options.DirectoryFiles)
                    continue;
                File.Delete(file.FullName);
                closedBytes -= file.Length;
                count--;
            }
            if (closedBytes + reserved + _options.PartBytes > _options.DirectoryBytes || count + 1 > _options.DirectoryFiles)
                throw new IOException("Crawler trace retention budget exhausted.");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.Read };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            var path = $"{_prefix}-{++_part:D3}.jsonl";
            _writer = new StreamWriter(new FileStream(path, options), new UTF8Encoding(false));
            _activePath = path;
            ActiveParts[path] = _options.PartBytes;
            _bytes = 0;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (!_disabled) Record("trace.closed");
            _disabled = true;
            _disposed = true;
            try { _writer?.Dispose(); }
            catch (IOException error) { Console.Error.WriteLine($"Crawler trace close failed: {error.Message}"); }
            lock (RetentionGate)
                if (_activePath is not null) ActiveParts.Remove(_activePath);
            Slots.Release();
        }
    }

    private sealed class TracedNetworkStream(Socket socket, CrawlerSessionTrace trace)
        : NetworkStream(socket, ownsSocket: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            try
            {
                var count = await base.ReadAsync(buffer, token);
                if (count == 0) trace.Record("wire.eof");
                else trace.Wire("wire.received", buffer.Span[..count]);
                return count;
            }
            catch (Exception error)
            {
                trace.Record("wire.readError", new { type = error.GetType().Name, error.Message });
                throw;
            }
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            try
            {
                await base.WriteAsync(buffer, token);
                trace.Wire("wire.sent", buffer.Span);
            }
            catch (Exception error)
            {
                trace.Record("wire.writeError", new { type = error.GetType().Name, error.Message, count = buffer.Length });
                throw;
            }
        }
    }
}
