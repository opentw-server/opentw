using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Hosting;
using OpenTW.Core;
using OpenTW.Data;
using OpenTW.Protocol;

namespace OpenTW.Server;

public sealed record ClientMapServiceOptions(
    TimeSpan TokenLifetime,
    int MaximumTokens,
    int IssuanceLimitPerMinute,
    int DownloadLimitPerMinute,
    int MaximumConcurrentDownloads,
    long DownloadBytesPerSecond,
    TimeSpan SupersededArtifactRetention,
    TimeSpan MaintenanceInterval)
{
    public static ClientMapServiceOptions Default { get; } = new(
        TimeSpan.FromMinutes(3), 4096, 12, 24, 4, 16 * 1024 * 1024,
        TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(1));
}

public sealed class ClientMapService : IDisposable
{
    private readonly IReadOnlyDictionary<string, OpenTwGame> _games;
    private readonly string _artifactDirectory;
    private readonly Uri _publicBaseUrl;
    private readonly TimeProvider _timeProvider;
    private readonly ClientMapServiceOptions _options;
    private readonly ConcurrentDictionary<(string GameKey, Guid UniverseId, long Revision), Lazy<ArtifactState>> _artifacts = new();
    private readonly object _lifetimeGate = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Func<OpenTwGame, string, OpenTwTopologySnapshot, CancellationToken, Task<ClientMapArtifact>> _buildArtifact;
    private readonly ConcurrentDictionary<string, MapToken> _tokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, FixedWindowCounter> _issuanceWindows = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, FixedWindowCounter> _downloadWindows = new(StringComparer.Ordinal);
    private int _activeDownloads;
    private readonly ITimer _maintenanceTimer;
    private long _descriptorsIssued;
    private long _descriptorRequestsRejected;
    private long _downloadsStarted;
    private long _downloadsCompleted;
    private long _downloadRequestsRateLimited;
    private long _downloadRequestsBusy;
    private long _downloadRequestsUnauthorized;
    private long _downloadRequestsUniverseChanged;
    private long _downloadFailures;
    private long _bytesServed;
    private long _artifactsRemoved;
    private int _disposed;
    private long _lastDiskSweepTicks;

    public ClientMapService(
        IReadOnlyDictionary<string, OpenTwGame> games,
        string artifactDirectory,
        Uri publicBaseUrl,
        TimeProvider? timeProvider = null,
        TimeSpan? tokenLifetime = null,
        ClientMapServiceOptions? options = null)
        : this(games, artifactDirectory, publicBaseUrl, timeProvider, tokenLifetime, options,
            (game, directory, topology, token) => ClientMapArtifactBuilder.BuildAsync(
                game, directory, topology: topology, cancellationToken: token))
    {
    }

    internal ClientMapService(
        IReadOnlyDictionary<string, OpenTwGame> games,
        string artifactDirectory,
        Uri publicBaseUrl,
        TimeProvider? timeProvider,
        TimeSpan? tokenLifetime,
        ClientMapServiceOptions? options,
        Func<OpenTwGame, string, OpenTwTopologySnapshot, CancellationToken, Task<ClientMapArtifact>> buildArtifact)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactDirectory);
        ArgumentNullException.ThrowIfNull(publicBaseUrl);
        ArgumentNullException.ThrowIfNull(buildArtifact);
        if (!publicBaseUrl.IsAbsoluteUri)
            throw new ArgumentException("The client-map public URL must be absolute.", nameof(publicBaseUrl));
        if (publicBaseUrl.Scheme != Uri.UriSchemeHttps && !IsLoopback(publicBaseUrl.Host))
            throw new ArgumentException("Plain HTTP client-map URLs are permitted only for loopback development.", nameof(publicBaseUrl));

        _options = options ?? ClientMapServiceOptions.Default;
        if (tokenLifetime is not null)
            _options = _options with { TokenLifetime = tokenLifetime.Value };
        ValidateOptions(_options);
        _games = games;
        _buildArtifact = buildArtifact;
        _artifactDirectory = artifactDirectory;
        _publicBaseUrl = publicBaseUrl.AbsoluteUri.EndsWith('/')
            ? publicBaseUrl
            : new Uri(publicBaseUrl.AbsoluteUri + '/', UriKind.Absolute);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _maintenanceTimer = _timeProvider.CreateTimer(
            _ => RunMaintenance(), null, _options.MaintenanceInterval, _options.MaintenanceInterval);
    }

    public void PrepareAll()
    {
        foreach (OpenTwGame game in _games.Values)
            _ = Prepare(game);
    }

    public Task<ClientMapArtifact> Prepare(OpenTwGame game) => GetOrStart(game).BuildTask;

    public ClientMapDescriptor? IssueDescriptor(OpenTwGame game, string clientAddress = "local")
    {
        ThrowIfDisposed();
        RunMaintenance();
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (!TryConsume(_issuanceWindows, clientAddress, _options.IssuanceLimitPerMinute, now))
        {
            Interlocked.Increment(ref _descriptorRequestsRejected);
            return null;
        }

        ArtifactState state = GetOrStart(game);
        state.Touch(now);
        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        DateTimeOffset expiresAtUtc = now + _options.TokenLifetime;
        lock (_lifetimeGate)
        {
            ThrowIfDisposed();
            if (_tokens.Count >= _options.MaximumTokens)
            {
                Interlocked.Increment(ref _descriptorRequestsRejected);
                return null;
            }
            _tokens[HashToken(token)] = new MapToken(game.Key, game.UniverseId, state.TopologyRevision, expiresAtUtc);
        }
        Interlocked.Increment(ref _descriptorsIssued);
        string relative = $"v1/games/{Uri.EscapeDataString(game.Key)}/universes/{game.UniverseId:D}/map";
        return new ClientMapDescriptor(
            game.Key, game.UniverseId, state.TopologyHash, game.SectorCount,
            new Uri(_publicBaseUrl, relative), token, expiresAtUtc);
    }

    public MapAuthorizationResult Authorize(
        string gameKey,
        Guid universeId,
        string? authorizationHeader,
        string clientAddress = "local")
    {
        ThrowIfDisposed();
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (!_games.TryGetValue(gameKey, out OpenTwGame? activeGame) || activeGame.UniverseId != universeId)
        {
            Interlocked.Increment(ref _downloadRequestsUniverseChanged);
            return MapAuthorizationResult.UniverseChanged;
        }
        if (string.IsNullOrWhiteSpace(authorizationHeader) ||
            !authorizationHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _downloadRequestsUnauthorized);
            return MapAuthorizationResult.Unauthorized;
        }

        string token = authorizationHeader[7..].Trim();
        if (!_tokens.TryGetValue(HashToken(token), out MapToken? grant) ||
            grant.ExpiresAtUtc <= now || grant.UniverseId != universeId ||
            !grant.GameKey.Equals(gameKey, StringComparison.OrdinalIgnoreCase))
        {
            Interlocked.Increment(ref _downloadRequestsUnauthorized);
            return MapAuthorizationResult.Unauthorized;
        }
        if (grant.TopologyRevision != activeGame.TopologyRevision)
        {
            Interlocked.Increment(ref _downloadRequestsUniverseChanged);
            return MapAuthorizationResult.UniverseChanged;
        }
        if (!TryConsume(_downloadWindows, clientAddress, _options.DownloadLimitPerMinute, now))
        {
            Interlocked.Increment(ref _downloadRequestsRateLimited);
            return MapAuthorizationResult.RateLimited;
        }
        ArtifactState state = GetOrStart(activeGame);
        lock (_lifetimeGate)
        {
            ThrowIfDisposed();
            if (!_games.TryGetValue(gameKey, out var current) || current.UniverseId != universeId ||
                current.TopologyRevision != grant.TopologyRevision || state.TopologyRevision != grant.TopologyRevision)
                return MapAuthorizationResult.UniverseChanged;
            state.Touch(now);
            if (!state.BuildTask.IsCompleted)
                return MapAuthorizationResult.Preparing;
            if (!state.BuildTask.IsCompletedSuccessfully)
            {
                Interlocked.Increment(ref _downloadFailures);
                return MapAuthorizationResult.Failed;
            }
            if (_activeDownloads >= _options.MaximumConcurrentDownloads)
            {
                Interlocked.Increment(ref _downloadRequestsBusy);
                return MapAuthorizationResult.Busy;
            }

            _activeDownloads++;
            state.AddDownload();
            Interlocked.Increment(ref _downloadsStarted);
            return MapAuthorizationResult.Success(state.BuildTask.Result, new MapDownloadLease(this, state));
        }
    }

    public async Task StreamAsync(MapAuthorizationResult authorization, Stream destination, CancellationToken cancellationToken)
    {
        if (authorization.Status != MapAuthorizationStatus.Success ||
            authorization.Artifact is null || authorization.Lease is null)
            throw new InvalidOperationException("A successful map authorization is required.");

        long sent = 0;
        long started = Stopwatch.GetTimestamp();
        try
        {
            await using var source = new FileStream(
                authorization.Artifact.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
            byte[] buffer = new byte[128 * 1024];
            while (true)
            {
                int read = await source.ReadAsync(buffer, cancellationToken);
                if (read == 0)
                    break;
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                sent += read;
                if (_options.DownloadBytesPerSecond > 0)
                {
                    TimeSpan expected = TimeSpan.FromSeconds((double)sent / _options.DownloadBytesPerSecond);
                    TimeSpan actual = Stopwatch.GetElapsedTime(started);
                    if (expected > actual)
                        await Task.Delay(expected - actual, _timeProvider, cancellationToken);
                }
            }
            Interlocked.Increment(ref _downloadsCompleted);
        }
        catch
        {
            Interlocked.Increment(ref _downloadFailures);
            throw;
        }
        finally
        {
            Interlocked.Add(ref _bytesServed, sent);
        }
    }

    public ClientMapMetrics CaptureMetrics() => new(
        Interlocked.Read(ref _descriptorsIssued), Interlocked.Read(ref _descriptorRequestsRejected),
        Interlocked.Read(ref _downloadsStarted), Interlocked.Read(ref _downloadsCompleted),
        Interlocked.Read(ref _downloadRequestsRateLimited), Interlocked.Read(ref _downloadRequestsBusy),
        Interlocked.Read(ref _downloadRequestsUnauthorized), Interlocked.Read(ref _downloadRequestsUniverseChanged),
        Interlocked.Read(ref _downloadFailures), Interlocked.Read(ref _bytesServed),
        Interlocked.Read(ref _artifactsRemoved),
        Volatile.Read(ref _activeDownloads),
        _tokens.Count, _artifacts.Count);

    public void RunMaintenance()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        DateTimeOffset now = _timeProvider.GetUtcNow();
        foreach ((string key, MapToken token) in _tokens)
        {
            if (token.ExpiresAtUtc <= now)
                _tokens.TryRemove(key, out _);
        }
        RemoveIdleWindows(_issuanceWindows, now);
        RemoveIdleWindows(_downloadWindows, now);
        var activeRevisions = _games.Values
            .Select(game => (game.Key.ToUpperInvariant(), game.UniverseId, game.TopologyRevision)).ToHashSet();
        foreach (var entry in _artifacts)
        {
            if (!entry.Value.IsValueCreated) continue;
            var state = entry.Value.Value;
            lock (_lifetimeGate)
            {
                bool retainedByToken = _tokens.Values.Any(token =>
                    token.UniverseId == entry.Key.UniverseId && token.TopologyRevision == entry.Key.Revision &&
                    token.GameKey.Equals(entry.Key.GameKey, StringComparison.OrdinalIgnoreCase));
                if (activeRevisions.Contains(entry.Key) || !state.BuildTask.IsCompleted || state.ActiveDownloads != 0 || retainedByToken ||
                    now - state.LastAccessUtc < _options.SupersededArtifactRetention)
                    continue;
                if (!((ICollection<KeyValuePair<(string, Guid, long), Lazy<ArtifactState>>>)_artifacts).Remove(entry))
                    continue;
                if (state.BuildTask.IsCompletedSuccessfully)
                {
                    try { File.Delete(state.BuildTask.Result.Path); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                Interlocked.Increment(ref _artifactsRemoved);
            }
        }
        CollectOrphanedArtifacts(now);
    }

    public void Dispose()
    {
        lock (_lifetimeGate)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
        }
        _maintenanceTimer.Dispose();
        _shutdown.Cancel();
        _shutdown.Dispose();
    }

    private ArtifactState GetOrStart(OpenTwGame game)
    {
        ThrowIfDisposed();
        while (true)
        {
            var key = (game.Key.ToUpperInvariant(), game.UniverseId, game.TopologyRevision);
            var candidate = new Lazy<ArtifactState>(() => CreateArtifact(game, key.Item3));
            Lazy<ArtifactState> entry;
            lock (_lifetimeGate)
            {
                ThrowIfDisposed();
                entry = _artifacts.GetOrAdd(key, candidate);
            }
            ArtifactState state;
            try { state = entry.Value; }
            catch (TopologyChangedException)
            {
                ((ICollection<KeyValuePair<(string, Guid, long), Lazy<ArtifactState>>>)_artifacts)
                    .Remove(new(key, entry));
                continue;
            }
            catch
            {
                ((ICollection<KeyValuePair<(string, Guid, long), Lazy<ArtifactState>>>)_artifacts)
                    .Remove(new(key, entry));
                throw;
            }
            if (ReferenceEquals(entry, candidate) || !(state.BuildTask.IsFaulted || state.BuildTask.IsCanceled ||
                state.BuildTask.IsCompletedSuccessfully && !File.Exists(state.BuildTask.Result.Path)))
                return state;
            ((ICollection<KeyValuePair<(string, Guid, long), Lazy<ArtifactState>>>)_artifacts)
                .Remove(new(key, entry));
        }
    }

    private ArtifactState CreateArtifact(OpenTwGame game, long expectedRevision)
    {
        ThrowIfDisposed();
        var topology = game.CaptureTopology();
        if (topology.Revision != expectedRevision) throw new TopologyChangedException();
        var task = _buildArtifact(game, _artifactDirectory, topology, _shutdown.Token);
        _ = task.ContinueWith(completed => { _ = completed.Exception; },
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return new ArtifactState(ClientMapArtifactBuilder.ComputeTopologyHash(topology.Rows),
            task, _timeProvider.GetUtcNow(), topology.Revision);
    }

    private sealed class TopologyChangedException : Exception;

    private void CollectOrphanedArtifacts(DateTimeOffset now)
    {
        var previous = Interlocked.Read(ref _lastDiskSweepTicks);
        if (now.UtcTicks - previous < _options.MaintenanceInterval.Ticks ||
            Interlocked.CompareExchange(ref _lastDiskSweepTicks, now.UtcTicks, previous) != previous)
            return;
        try
        {
            if (!Directory.Exists(_artifactDirectory)) return;
            foreach (var path in Directory.EnumerateFiles(_artifactDirectory, "*.jsonseq.gz"))
            {
                lock (_lifetimeGate)
                {
                    var fileName = Path.GetFileName(path);
                    var protectedFile = _artifacts.Any(entry => entry.Value.IsValueCreated
                        ? fileName.Equals(ClientMapArtifactBuilder.GetFileName(entry.Key.GameKey, entry.Key.UniverseId,
                            entry.Key.Revision, entry.Value.Value.TopologyHash), StringComparison.OrdinalIgnoreCase)
                        : entry.Key.Revision == 0
                            ? fileName.Equals(ClientMapArtifactBuilder.GetFileNamePrefix(entry.Key.GameKey, entry.Key.UniverseId, 0) + ".jsonseq.gz", StringComparison.OrdinalIgnoreCase)
                            : fileName.StartsWith(ClientMapArtifactBuilder.GetFileNamePrefix(entry.Key.GameKey, entry.Key.UniverseId, entry.Key.Revision), StringComparison.OrdinalIgnoreCase));
                    if (protectedFile ||
                        now.UtcDateTime - File.GetLastWriteTimeUtc(path) < _options.SupersededArtifactRetention)
                        continue;
                    File.Delete(path);
                    Interlocked.Increment(ref _artifactsRemoved);
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static bool TryConsume(
        ConcurrentDictionary<string, FixedWindowCounter> windows,
        string address,
        int limit,
        DateTimeOffset now) =>
        windows.GetOrAdd(NormalizeAddress(address), _ => new FixedWindowCounter()).TryConsume(now, limit);

    private static void RemoveIdleWindows(ConcurrentDictionary<string, FixedWindowCounter> windows, DateTimeOffset now)
    {
        foreach ((string key, FixedWindowCounter counter) in windows)
        {
            if (now - counter.LastSeenUtc > TimeSpan.FromMinutes(2))
                windows.TryRemove(key, out _);
        }
    }

    private static string NormalizeAddress(string address) =>
        string.IsNullOrWhiteSpace(address) ? "unknown" : address.Trim().ToLowerInvariant();

    private static void ValidateOptions(ClientMapServiceOptions options)
    {
        if (options.TokenLifetime <= TimeSpan.Zero || options.TokenLifetime > TimeSpan.FromMinutes(5) ||
            options.MaximumTokens < 1 || options.IssuanceLimitPerMinute < 1 ||
            options.DownloadLimitPerMinute < 1 || options.MaximumConcurrentDownloads < 1 ||
            options.DownloadBytesPerSecond < 0 || options.SupersededArtifactRetention < TimeSpan.Zero ||
            options.MaintenanceInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(options));
    }

    private void CompleteDownload(ArtifactState state)
    {
        lock (_lifetimeGate)
        {
            state.RemoveDownload();
            _activeDownloads--;
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
    private static string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        (System.Net.IPAddress.TryParse(host, out System.Net.IPAddress? address) && System.Net.IPAddress.IsLoopback(address));

    private sealed record MapToken(string GameKey, Guid UniverseId, long TopologyRevision, DateTimeOffset ExpiresAtUtc);

    internal sealed class ArtifactState(string topologyHash, Task<ClientMapArtifact> buildTask, DateTimeOffset lastAccessUtc, long topologyRevision = 0)
    {
        private long _lastAccessTicks = lastAccessUtc.UtcTicks;
        private int _activeDownloads;
        public string TopologyHash { get; } = topologyHash;
        public long TopologyRevision { get; } = topologyRevision;
        public Task<ClientMapArtifact> BuildTask { get; } = buildTask;
        public DateTimeOffset LastAccessUtc => new(Interlocked.Read(ref _lastAccessTicks), TimeSpan.Zero);
        public int ActiveDownloads => Volatile.Read(ref _activeDownloads);
        public void Touch(DateTimeOffset now) => Interlocked.Exchange(ref _lastAccessTicks, now.UtcTicks);
        public void AddDownload() => Interlocked.Increment(ref _activeDownloads);
        public void RemoveDownload() => Interlocked.Decrement(ref _activeDownloads);
    }

    private sealed class FixedWindowCounter
    {
        private readonly object _gate = new();
        private DateTimeOffset _windowStartUtc;
        private int _count;
        public DateTimeOffset LastSeenUtc { get; private set; }
        public bool TryConsume(DateTimeOffset now, int limit)
        {
            lock (_gate)
            {
                LastSeenUtc = now;
                if (_windowStartUtc == default || now - _windowStartUtc >= TimeSpan.FromMinutes(1))
                {
                    _windowStartUtc = now;
                    _count = 0;
                }
                if (_count >= limit)
                    return false;
                _count++;
                return true;
            }
        }
    }

    public sealed class MapDownloadLease : IDisposable
    {
        private ClientMapService? _owner;
        private readonly ArtifactState _state;
        internal MapDownloadLease(ClientMapService owner, ArtifactState state)
        {
            _owner = owner;
            _state = state;
        }
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.CompleteDownload(_state);
    }
}

public sealed record ClientMapMetrics(
    long DescriptorsIssued, long DescriptorRequestsRejected,
    long DownloadsStarted, long DownloadsCompleted,
    long DownloadRequestsRateLimited, long DownloadRequestsBusy,
    long DownloadRequestsUnauthorized, long DownloadRequestsUniverseChanged,
    long DownloadFailures, long BytesServed, long ArtifactsRemoved,
    int ActiveDownloads, int ActiveTokens, int Artifacts);

public sealed record MapAuthorizationResult(
    MapAuthorizationStatus Status,
    ClientMapArtifact? Artifact = null,
    ClientMapService.MapDownloadLease? Lease = null)
{
    public static readonly MapAuthorizationResult Unauthorized = new(MapAuthorizationStatus.Unauthorized);
    public static readonly MapAuthorizationResult UniverseChanged = new(MapAuthorizationStatus.UniverseChanged);
    public static readonly MapAuthorizationResult Preparing = new(MapAuthorizationStatus.Preparing);
    public static readonly MapAuthorizationResult Failed = new(MapAuthorizationStatus.Failed);
    public static readonly MapAuthorizationResult RateLimited = new(MapAuthorizationStatus.RateLimited);
    public static readonly MapAuthorizationResult Busy = new(MapAuthorizationStatus.Busy);
    public static MapAuthorizationResult Success(ClientMapArtifact artifact, ClientMapService.MapDownloadLease lease) =>
        new(MapAuthorizationStatus.Success, artifact, lease);
}

public enum MapAuthorizationStatus { Success, Unauthorized, UniverseChanged, Preparing, Failed, RateLimited, Busy }

public static class ClientMapDataServer
{
    public static Task Start(int port, ClientMapService service, bool loopbackOnly, CancellationToken cancellationToken)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(
            loopbackOnly ? System.Net.IPAddress.Loopback : System.Net.IPAddress.Any,
            port, listen => listen.Protocols = HttpProtocols.Http1));
        WebApplication app = builder.Build();
        app.MapGet("/health", () => Results.Json(new { status = "ok" }));
        app.MapGet("/metrics", () => Results.Json(service.CaptureMetrics()));
        app.MapGet(
            "/v1/games/{gameKey}/universes/{universeId:guid}/map",
            async (HttpContext context, string gameKey, Guid universeId) =>
            {
                string address = ResolveClientAddress(context);
                MapAuthorizationResult authorization = service.Authorize(
                    gameKey, universeId, context.Request.Headers.Authorization.ToString(), address);
                switch (authorization.Status)
                {
                    case MapAuthorizationStatus.Unauthorized:
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized; return;
                    case MapAuthorizationStatus.UniverseChanged:
                        context.Response.StatusCode = StatusCodes.Status409Conflict; return;
                    case MapAuthorizationStatus.Preparing:
                        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                        context.Response.Headers.RetryAfter = "1"; return;
                    case MapAuthorizationStatus.Failed:
                        context.Response.StatusCode = StatusCodes.Status500InternalServerError; return;
                    case MapAuthorizationStatus.RateLimited:
                    case MapAuthorizationStatus.Busy:
                        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                        context.Response.Headers.RetryAfter = "1"; return;
                }

                using (authorization.Lease!)
                {
                    ClientMapArtifact artifact = authorization.Artifact!;
                    string etag = $"\"{artifact.TopologyHash}\"";
                    if (context.Request.Headers.IfNoneMatch.Any(value => value == etag))
                    {
                        context.Response.StatusCode = StatusCodes.Status304NotModified;
                        return;
                    }
                    context.Response.StatusCode = StatusCodes.Status200OK;
                    context.Response.ContentType = "application/json-seq";
                    context.Response.ContentLength = artifact.CompressedLength;
                    context.Response.Headers.ContentEncoding = "gzip";
                    context.Response.Headers.ETag = etag;
                    context.Response.Headers.CacheControl = "private, no-store";
                    context.Response.Headers["Content-Digest"] = artifact.ContentDigest;
                    await service.StreamAsync(authorization, context.Response.Body, context.RequestAborted);
                }
            });
        return RunAsync(app, cancellationToken);
    }

    private static string ResolveClientAddress(HttpContext context)
    {
        System.Net.IPAddress? remote = context.Connection.RemoteIpAddress;
        if (remote is not null && System.Net.IPAddress.IsLoopback(remote) &&
            context.Request.Headers.TryGetValue("X-Forwarded-For", out var forwarded))
        {
            string candidate = forwarded.ToString().Split(',', 2)[0].Trim();
            if (System.Net.IPAddress.TryParse(candidate, out System.Net.IPAddress? parsed))
                return parsed.ToString();
        }
        return remote?.ToString() ?? "unknown";
    }

    private static async Task RunAsync(WebApplication app, CancellationToken cancellationToken)
    {
        await using (app)
        {
            await app.StartAsync(cancellationToken);
            try { await app.WaitForShutdownAsync(cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        }
    }
}
