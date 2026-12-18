using OpenTW.Core;
using System.Collections.Concurrent;

namespace OpenTW.Data;

public sealed class GameStateSaveCoordinator : IAsyncDisposable
{
    private readonly JsonGameStateStore _store;
    private readonly IReadOnlyDictionary<string, OpenTwGame> _games;
    private readonly TimeSpan _debounce;
    private readonly TimeSpan _largeGameDebounce;
    private readonly TimeSpan _maximumDebounce;
    private readonly Action<Exception>? _onSaveError;
    private readonly Action<TimeSpan>? _onSaveCompleted;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly SemaphoreSlim _signal = new(0, 1);
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly Task _worker;
    private readonly ConcurrentDictionary<string, byte> _dirtyGames =
        new(StringComparer.OrdinalIgnoreCase);
    private int _saveRequested;
    private long _requestVersion;
    private int _disposed;

    public GameStateSaveCoordinator(
        JsonGameStateStore store,
        IReadOnlyDictionary<string, OpenTwGame> games,
        TimeSpan? debounce = null,
        TimeSpan? largeGameDebounce = null,
        Action<Exception>? onSaveError = null,
        Action<TimeSpan>? onSaveCompleted = null,
        TimeSpan? maximumDebounce = null)
    {
        _store = store;
        _games = games;
        _debounce = debounce ?? TimeSpan.FromSeconds(1);
        _largeGameDebounce = largeGameDebounce ?? TimeSpan.FromSeconds(30);
        _maximumDebounce = maximumDebounce ?? TimeSpan.FromMinutes(1);
        if (_maximumDebounce <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(maximumDebounce));
        _onSaveError = onSaveError;
        _onSaveCompleted = onSaveCompleted;
        _worker = RunAsync();
    }

    public void RequestSave()
    {
        RequestSave(_games.Keys);
    }

    public void RequestSave(string gameKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameKey);
        RequestSave([gameKey]);
    }

    public void RequestSave(IEnumerable<string> gameKeys)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        foreach (var gameKey in gameKeys)
        {
            if (!string.IsNullOrWhiteSpace(gameKey))
            {
                _dirtyGames[gameKey] = 0;
            }
        }

        if (!_dirtyGames.IsEmpty && Interlocked.Exchange(ref _saveRequested, 1) == 0)
        {
            Signal();
        }
    }

    public void RequestSaveAfterIdle()
    {
        RequestSaveAfterIdle(_games.Keys);
    }

    public void RequestSaveAfterIdle(string gameKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameKey);
        RequestSaveAfterIdle([gameKey]);
    }

    public void RequestSaveAfterIdle(IEnumerable<string> gameKeys)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        foreach (var gameKey in gameKeys)
        {
            if (!string.IsNullOrWhiteSpace(gameKey))
            {
                _dirtyGames[gameKey] = 0;
            }
        }

        Interlocked.Increment(ref _requestVersion);
        if (!_dirtyGames.IsEmpty && Interlocked.Exchange(ref _saveRequested, 1) == 0)
        {
            Signal();
        }
    }

    public async Task FlushAsync(CancellationToken cancellationToken = default)
    {
        foreach (var gameKey in _games.Keys)
        {
            _dirtyGames[gameKey] = 0;
        }

        Interlocked.Exchange(ref _saveRequested, 0);
        while (_signal.Wait(0))
        {
        }
        try
        {
            await SaveCoreAsync(cancellationToken);
        }
        catch
        {
            RequestSave(_dirtyGames.Keys);
            throw;
        }
    }

    public async Task FlushAsync(string gameKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameKey);
        _dirtyGames[gameKey] = 0;
        try
        {
            await SaveCoreAsync(cancellationToken, gameKey);
        }
        catch
        {
            // Retaining dirty keys is insufficient if no worker wake remains.
            RequestSave(gameKey);
            throw;
        }
    }

    public Task WriteGameSnapshotAsync(string path, string gameKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameKey);
        if (!_games.TryGetValue(gameKey, out var game))
            throw new KeyNotFoundException($"Game '{gameKey}' does not exist.");
        // CaptureSnapshot takes the target's execution gate. No global flush or
        // save lock is needed for a separate, atomically written protection file.
        return _store.WritePortableSnapshotAsync(path, [game], cancellationToken);
    }

    public async Task CommitRosterReplacementAsync(OpenTwGame game, Action publish,
        CancellationToken cancellationToken)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            var roster = new Dictionary<string, OpenTwGame>(_games, StringComparer.OrdinalIgnoreCase)
            {
                [game.Key] = game
            };
            await _store.SaveChangedAsync(roster, [game.Key], cancellationToken);
            publish();
        }
        finally { _saveLock.Release(); }
    }

    public int TryAdvanceMaintenance(OpenTwGame game, CancellationToken cancellationToken)
    {
        if (!_saveLock.Wait(0, cancellationToken)) return 0;
        try
        {
            if (!_games.TryGetValue(game.Key, out var current) || !ReferenceEquals(game, current)) return 0;
            // Save workers take the save lock before entering a game. Keep the
            // same order so commands never have to take a save lock.
            game.TryAdvanceBackgroundActors(
                candidate => candidate.AdvanceMaintenanceActors(snapshot =>
                    _store.CommitExternAsync(_games, snapshot, cancellationToken).GetAwaiter().GetResult()),
                out var changes);
            return changes;
        }
        finally { _saveLock.Release(); }
    }

    public async Task WritePortableSnapshotAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            await _store.WritePortableSnapshotAsync(path, _games.Values, cancellationToken);
        }
        finally
        {
            _saveLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cancellation.Cancel();
        try
        {
            await _worker;
        }
        catch (OperationCanceledException)
        {
            // Expected while stopping the debounce worker.
        }

        await SaveCoreAsync(CancellationToken.None);
        _signal.Dispose();
        _saveLock.Dispose();
        _cancellation.Dispose();
    }

    private void Signal()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Flush and debounce can clear the request flag before an earlier
            // wake is consumed. That queued wake already covers this request.
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
            // A request admitted just before disposal no longer needs a wake.
        }
    }

    private async Task RunAsync()
    {
        var cancellationToken = _cancellation.Token;
        while (!cancellationToken.IsCancellationRequested)
        {
            await _signal.WaitAsync(cancellationToken);
            var debounceStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            while (true)
            {
                var observedVersion = Interlocked.Read(ref _requestVersion);
                var remaining = _maximumDebounce - System.Diagnostics.Stopwatch.GetElapsedTime(debounceStarted);
                if (remaining <= TimeSpan.Zero)
                {
                    Interlocked.Exchange(ref _saveRequested, 0);
                    break;
                }
                var idleDelay = ResolveDebounce();
                await Task.Delay(idleDelay < remaining ? idleDelay : remaining, cancellationToken);
                if (System.Diagnostics.Stopwatch.GetElapsedTime(debounceStarted) >= _maximumDebounce)
                {
                    Interlocked.Exchange(ref _saveRequested, 0);
                    break;
                }
                if (observedVersion != Interlocked.Read(ref _requestVersion))
                {
                    continue;
                }

                Interlocked.Exchange(ref _saveRequested, 0);
                if (observedVersion == Interlocked.Read(ref _requestVersion))
                {
                    break;
                }

                Interlocked.Exchange(ref _saveRequested, 1);
            }

            try
            {
                await SaveCoreAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _onSaveError?.Invoke(exception);
                // SaveCore restores dirty keys on failure. Retry even when no
                // more commands arrive, without spinning on unavailable storage.
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                RequestSave(_dirtyGames.Keys);
            }
        }
    }

    private async Task SaveCoreAsync(CancellationToken cancellationToken, string? targetGameKey = null)
    {
        await _saveLock.WaitAsync(cancellationToken);
        try
        {
            var dirtyGameKeys = targetGameKey is null ? _dirtyGames.Keys.ToArray() : [targetGameKey];
            foreach (var gameKey in dirtyGameKeys)
            {
                _dirtyGames.TryRemove(gameKey, out _);
            }
            if (dirtyGameKeys.Length == 0)
            {
                return;
            }

            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                await _store.SaveChangedAsync(_games, dirtyGameKeys, cancellationToken);
            }
            catch
            {
                foreach (var gameKey in dirtyGameKeys)
                {
                    _dirtyGames[gameKey] = 0;
                }
                throw;
            }
            _onSaveCompleted?.Invoke(
                System.Diagnostics.Stopwatch.GetElapsedTime(started));
        }
        finally
        {
            _saveLock.Release();
        }
    }

    private TimeSpan ResolveDebounce()
    {
        foreach (var gameKey in _dirtyGames.Keys)
        {
            if (_games.TryGetValue(gameKey, out var game) && game.SectorCount >= 100_000)
            {
                return _largeGameDebounce > _debounce ? _largeGameDebounce : _debounce;
            }
        }

        return _debounce;
    }
}
