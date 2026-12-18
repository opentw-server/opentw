using System.Collections.Concurrent;
using OpenTW.Protocol;

namespace OpenTW.Server;

internal sealed record AdminSessionSummary(
    string Id,
    string RemoteAddress,
    DateTimeOffset ConnectedAtUtc,
    string TraderName,
    string State,
    string? GameKey,
    string? PendingGameKey);

internal sealed class AdminSessionRegistry
{
    private sealed class Entry(
        OpenTwSession session,
        int node,
        string remoteAddress,
        DateTimeOffset connectedAtUtc,
        CancellationTokenSource cancellation,
        Func<string, CancellationToken, Task>? sendNotice)
    {
        public OpenTwSession Session { get; } = session;
        public int Node { get; } = node;
        public string RemoteAddress { get; } = remoteAddress;
        public DateTimeOffset ConnectedAtUtc { get; } = connectedAtUtc;
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Func<string, CancellationToken, Task>? SendNotice { get; } = sendNotice;
        public string? LastGameKey { get; set; }
        public string? AdmissionGameKey { get; set; }
        public string LastState { get; set; } = session.State;
        public AdminSessionOutput Output { get; } = new();
    }

    private readonly ConcurrentDictionary<Guid, Entry> _entries = [];
    private readonly HashSet<string> _blockedGames = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _maintenanceLock = new();
    private readonly HashSet<int> _usedNodes = [];
    private readonly Func<string, string?, object?, Task> _eventSink;
    private readonly TimeProvider _timeProvider;
    private readonly Func<bool> _serverAdmissionAllowed;

    public AdminSessionRegistry(
        Func<string, string?, object?, Task> eventSink,
        TimeProvider? timeProvider = null,
        Func<bool>? serverAdmissionAllowed = null)
    {
        _eventSink = eventSink;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _serverAdmissionAllowed = serverAdmissionAllowed ?? (() => true);
    }

    public IDisposable Register(
        OpenTwSession session,
        string remoteAddress,
        CancellationTokenSource cancellation,
        Func<string, CancellationToken, Task>? sendNotice = null)
    {
        Entry entry;
        lock (_maintenanceLock)
        {
            var node = 1;
            while (_usedNodes.Contains(node)) node++;
            entry = new Entry(session, node, remoteAddress, _timeProvider.GetUtcNow(), cancellation, sendNotice);
            if (!_entries.TryAdd(session.SessionId, entry))
                throw new InvalidOperationException($"Session '{session.SessionId:N}' is already registered.");
            _usedNodes.Add(node);
        }
        _ = EmitAsync("session.connected", null, Snapshot(entry));
        return new Lease(this, session.SessionId);
    }

    public bool CanEnterGame(OpenTwSession session, string key)
    {
        lock (_maintenanceLock)
        {
            if (!_serverAdmissionAllowed() || _blockedGames.Contains(key) || !_entries.TryGetValue(session.SessionId, out var entry)) return false;
            // Reserve admission before the protocol publishes PendingGameKey.
            entry.AdmissionGameKey = key;
            return true;
        }
    }

    public IDisposable BeginGameMaintenance(string key)
    {
        lock (_maintenanceLock)
        {
            if (!_blockedGames.Add(key))
            {
                throw new InvalidOperationException(
                    $"Game '{key}' already has an administration operation in progress.");
            }
        }
        return new GameMaintenanceLease(this, key);
    }

    public IReadOnlyList<AdminSessionSummary> List(string? key = null) =>
        _entries.Values
            .Select(Snapshot)
            .Where(session => key is null || string.Equals(
                session.GameKey ?? session.PendingGameKey,
                key,
                StringComparison.OrdinalIgnoreCase))
            .OrderBy(session => session.ConnectedAtUtc)
            .ToArray();

    public IReadOnlyList<ServerPlayerPresence> ListPublicPlayers() =>
        _entries.Values
            .Where(entry => entry.Session.State != "AwaitingName" && !entry.Cancellation.IsCancellationRequested)
            .Select(entry => new ServerPlayerPresence(entry.Node, entry.Session.TraderName,
                entry.Session.ActiveGameKey ?? entry.Session.PendingGameKey))
            .OrderBy(player => player.Node)
            .ToArray();

    public int CountForGame(string key)
    {
        lock (_maintenanceLock)
        {
            return _entries.Values.Count(entry => BelongsToGame(entry, key));
        }
    }

    public void ObserveOutput(OpenTwSession session, string? scope, ReadOnlyMemory<byte> bytes)
    {
        if (string.Equals(scope, session.ActiveGameKey, StringComparison.OrdinalIgnoreCase) &&
            _entries.TryGetValue(session.SessionId, out var entry))
            entry.Output.Append(scope, bytes.Span);
    }

    public bool TryReadOutput(string key, Guid id, long after, out AdminOutputBatch? output)
    {
        output = null;
        if (!_entries.TryGetValue(id, out var entry) ||
            !string.Equals(entry.Session.ActiveGameKey, key, StringComparison.OrdinalIgnoreCase)) return false;
        output = entry.Output.Read(key, after);
        // Recheck after reading: never follow a session into another game.
        return output is not null && string.Equals(entry.Session.ActiveGameKey, key, StringComparison.OrdinalIgnoreCase);
    }

    private static bool BelongsToGame(Entry entry, string key) =>
        string.Equals(entry.Session.ActiveGameKey, key, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(entry.Session.PendingGameKey, key, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(entry.AdmissionGameKey, key, StringComparison.OrdinalIgnoreCase);

    public void DisconnectGame(string key)
    {
        Entry[] entries;
        lock (_maintenanceLock)
        {
            entries = _entries.Values.Where(entry => BelongsToGame(entry, key)).ToArray();
        }
        foreach (var entry in entries)
        {
            CancelSession(entry);
        }
    }

    private static void CancelSession(Entry entry)
    {
        try { entry.Cancellation.Cancel(); }
        catch (ObjectDisposedException)
        {
            // The session can finish after a maintenance snapshot is captured.
        }
    }

    public Task BroadcastServerNoticeAsync(string notice, CancellationToken cancellationToken) =>
        Task.WhenAll(_entries.Values.Select(async entry =>
        {
            if (entry.SendNotice is null || entry.Cancellation.IsCancellationRequested) return;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            try { await entry.SendNotice(notice, deadline.Token); }
            catch (Exception error) when (error is IOException or System.Net.Sockets.SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // A stalled socket must not prevent other players receiving a warning.
                CancelSession(entry);
            }
        }));

    public void NotifyChanged(OpenTwSession session)
    {
        if (!_entries.TryGetValue(session.SessionId, out var entry)) return;
        lock (_maintenanceLock)
        {
            entry.AdmissionGameKey = session.ActiveGameKey ?? session.PendingGameKey;
        }
        var gameKey = session.ActiveGameKey;
        entry.Output.SetGame(gameKey);
        var stateChanged = !entry.LastState.Equals(session.State, StringComparison.Ordinal);
        var gameChanged = !string.Equals(
            entry.LastGameKey,
            gameKey,
            StringComparison.OrdinalIgnoreCase);
        if (!stateChanged && !gameChanged) return;
        var previousGame = entry.LastGameKey;
        entry.LastState = session.State;
        entry.LastGameKey = gameKey;
        _ = EmitAsync("session.updated", gameKey ?? previousGame, Snapshot(entry));
        if (gameChanged)
        {
            if (previousGame is not null)
            {
                _ = EmitOnlineCountAsync(previousGame);
            }
            if (gameKey is not null)
            {
                _ = EmitOnlineCountAsync(gameKey);
            }
        }
    }

    public async Task WaitForGameToEmptyAsync(
        string key,
        bool disconnect,
        CancellationToken cancellationToken)
    {
        if (disconnect) DisconnectGame(key);
        while (CountForGame(key) > 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }
    }

    private void Unregister(Guid id)
    {
        Entry? entry;
        lock (_maintenanceLock)
        {
            if (!_entries.TryRemove(id, out entry)) return;
            _usedNodes.Remove(entry.Node);
        }
        var gameKey = entry.Session.ActiveGameKey ?? entry.LastGameKey;
        _ = EmitAsync("session.disconnected", gameKey, Snapshot(entry));
        if (gameKey is not null) _ = EmitOnlineCountAsync(gameKey);
    }

    private void EndGameMaintenance(string key)
    {
        lock (_maintenanceLock)
        {
            _blockedGames.Remove(key);
        }
    }

    private Task EmitOnlineCountAsync(string key) => _eventSink(
        "game.online-count.changed",
        key,
        new { onlineSessions = CountForGame(key) });

    private Task EmitAsync(string type, string? key, object payload) =>
        _eventSink(type, key, payload);

    private static AdminSessionSummary Snapshot(Entry entry) => new(
        entry.Session.SessionId.ToString("N"),
        entry.RemoteAddress,
        entry.ConnectedAtUtc,
        entry.Session.TraderName,
        entry.Session.State,
        entry.Session.ActiveGameKey,
        entry.Session.PendingGameKey);

    private sealed class Lease(AdminSessionRegistry owner, Guid id) : IDisposable
    {
        private AdminSessionRegistry? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Unregister(id);
    }

    private sealed class GameMaintenanceLease(AdminSessionRegistry owner, string key) : IDisposable
    {
        private AdminSessionRegistry? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.EndGameMaintenance(key);
    }
}
