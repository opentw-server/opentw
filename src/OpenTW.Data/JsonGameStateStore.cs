using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Concurrent;
using OpenTW.Core;

namespace OpenTW.Data;

public sealed record OpenTwServerSnapshot(
    int SchemaVersion,
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<OpenTwGameSnapshot> Games);

public sealed record OpenTwGameShardReference(string Key, string RelativePath);

public sealed record OpenTwStateManifest(
    string Format,
    int SchemaVersion,
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<OpenTwGameShardReference> GameShards);

public sealed record OpenTwGameLoadResult(
    IReadOnlyDictionary<string, OpenTwGame> Games,
    bool LoadedSnapshot,
    bool UsedBackup,
    string StatePath);

public sealed class JsonGameStateStore
{
    public const int CurrentServerSnapshotSchemaVersion = 1;
    public const int CurrentManifestSchemaVersion = 1;
    public const string ShardedStateFormat = "opentw-sharded-state";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly TimeProvider _timeProvider;
    private readonly int _dailyLogLineLimit;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _primaryKnownUnreadable;

    public JsonGameStateStore(
        string statePath,
        TimeProvider? timeProvider = null,
        int dailyLogLineLimit = OpenTwGame.DefaultDailyLogLineLimit)
    {
        if (string.IsNullOrWhiteSpace(statePath))
        {
            throw new ArgumentException("State path cannot be empty.", nameof(statePath));
        }

        StatePath = Path.GetFullPath(statePath);
        _timeProvider = timeProvider ?? TimeProvider.System;
        if (dailyLogLineLimit is < 1 or > OpenTwGame.MaximumDailyLogLineLimit)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dailyLogLineLimit),
                $"Daily-log line limit must be between 1 and {OpenTwGame.MaximumDailyLogLineLimit:N0}.");
        }

        _dailyLogLineLimit = dailyLogLineLimit;
        CleanupStaleTemporaryFiles(StatePath);
        CleanupStaleTemporaryFiles(ShardDirectoryPath);
    }

    public string StatePath { get; }

    public string BackupPath => StatePath + ".bak";

    public string BackupRestoreMarkerPath => StatePath + ".restore-pending";

    public bool BackupRestoreRequiresAcknowledgement => Path.Exists(BackupRestoreMarkerPath);

    public void AcknowledgeBackupRestore() => File.Delete(BackupRestoreMarkerPath);

    public string ShardDirectoryPath => StatePath + ".games";

    public Task<bool> UsesShardedStateAsync(CancellationToken cancellationToken = default) =>
        File.Exists(StatePath)
            ? IsShardedManifestAsync(StatePath, cancellationToken)
            : Task.FromResult(false);

    public async Task<OpenTwGameLoadResult> LoadOrCreateDemoAsync(
        CancellationToken cancellationToken = default)
    {
        if (!Path.Exists(StatePath) && !Path.Exists(BackupPath))
        {
            Volatile.Write(ref _primaryKnownUnreadable, 0);
            return CreateDemoResult();
        }

        try
        {
            var games = await LoadFileAsync(StatePath, cancellationToken);
            Volatile.Write(ref _primaryKnownUnreadable, 0);
            return new OpenTwGameLoadResult(games, LoadedSnapshot: true, UsedBackup: false, StatePath);
        }
        catch (Exception primaryError) when (IsRecoverableLoadError(primaryError))
        {
            if (!File.Exists(BackupPath))
            {
                throw new InvalidDataException(
                    $"OpenTW state file '{StatePath}' is unreadable and no backup exists.",
                    primaryError);
            }

            try
            {
                var games = await LoadFileAsync(BackupPath, cancellationToken);
                Volatile.Write(ref _primaryKnownUnreadable, 1);
                return new OpenTwGameLoadResult(games, LoadedSnapshot: true, UsedBackup: true, StatePath);
            }
            catch (Exception backupError) when (IsRecoverableLoadError(backupError))
            {
                throw new InvalidDataException(
                    $"OpenTW state file '{StatePath}' and backup '{BackupPath}' are unreadable.",
                    new AggregateException(primaryError, backupError));
            }
        }
    }

    public Task SaveAsync(
        IEnumerable<OpenTwGame> games,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(games);
        var gameMap = games.ToDictionary(game => game.Key, StringComparer.OrdinalIgnoreCase);
        return SaveChangedAsync(gameMap, gameMap.Keys, cancellationToken);
    }

    public Task SaveChangedAsync(
        IReadOnlyDictionary<string, OpenTwGame> games,
        IEnumerable<string> changedGameKeys,
        CancellationToken cancellationToken = default) =>
        SaveChangedAsync(games, changedGameKeys, cancellationToken, preserveBackup: false);

    internal Task CommitExternAsync(IReadOnlyDictionary<string, OpenTwGame> games,
        OpenTwGameSnapshot snapshot, CancellationToken cancellationToken) =>
        SaveChangedAsync(games, [snapshot.Key], cancellationToken, preserveBackup: false, snapshot);

    internal async Task RestorePrimaryAsync(
        IEnumerable<OpenTwGame> games, CancellationToken cancellationToken)
    {
        var gameMap = games.ToDictionary(game => game.Key, StringComparer.OrdinalIgnoreCase);
        // Publish the marker first so a crash at either commit boundary cannot
        // leave pre-restore administration tokens valid after startup.
        await WriteJsonAtomicallyAsync(BackupRestoreMarkerPath,
            new { RestoreId = Guid.NewGuid(), PreparedAtUtc = _timeProvider.GetUtcNow() }, cancellationToken);
        await SaveChangedAsync(gameMap, gameMap.Keys, cancellationToken, preserveBackup: true);
    }

    private async Task SaveChangedAsync(
        IReadOnlyDictionary<string, OpenTwGame> games,
        IEnumerable<string> changedGameKeys,
        CancellationToken cancellationToken,
        bool preserveBackup, OpenTwGameSnapshot? preparedSnapshot = null)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(changedGameKeys);
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            // Retain this checkpoint's game identities across concurrent roster edits.
            var roster = games is ConcurrentDictionary<string, OpenTwGame> concurrent
                ? new Dictionary<string, OpenTwGame>(concurrent.ToArray(), StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, OpenTwGame>(games, StringComparer.OrdinalIgnoreCase);
            await SaveChangedCoreAsync(roster, changedGameKeys, cancellationToken, preserveBackup, preparedSnapshot);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task WritePortableSnapshotAsync(
        string path,
        IEnumerable<OpenTwGame> games,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(games);
        var snapshots = games
            .OrderBy(game => game.Key, StringComparer.OrdinalIgnoreCase)
            .Select(game => game.CaptureSnapshot())
            .ToArray();
        if (snapshots.Length == 0)
        {
            throw new InvalidOperationException("Cannot save an empty OpenTW server snapshot.");
        }

        await WriteJsonAtomicallyAsync(
            Path.GetFullPath(path),
            new OpenTwServerSnapshot(
                CurrentServerSnapshotSchemaVersion,
                _timeProvider.GetUtcNow(),
                snapshots),
            cancellationToken);
    }

    private async Task SaveChangedCoreAsync(
        IReadOnlyDictionary<string, OpenTwGame> games,
        IEnumerable<string> changedGameKeys,
        CancellationToken cancellationToken,
        bool preserveBackup, OpenTwGameSnapshot? preparedSnapshot)
    {
        OpenTwStateManifest? previousManifest = null;
        var primaryWasLegacy = false;
        if (!preserveBackup && Volatile.Read(ref _primaryKnownUnreadable) == 0 && File.Exists(StatePath))
        {
            try
            {
                if (await IsShardedManifestAsync(StatePath, cancellationToken))
                {
                    previousManifest = await ReadManifestAsync(StatePath, cancellationToken);
                }
                else
                {
                    primaryWasLegacy = true;
                }
            }
            catch (Exception exception) when (IsRecoverableLoadError(exception))
            {
                Volatile.Write(ref _primaryKnownUnreadable, 1);
            }
        }

        var previousByKey = previousManifest?.GameShards.ToDictionary(
            shard => shard.Key,
            StringComparer.OrdinalIgnoreCase)
            ?? new Dictionary<string, OpenTwGameShardReference>(StringComparer.OrdinalIgnoreCase);
        var currentKeys = games.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var requestedKeys = changedGameKeys
            .Where(currentKeys.Contains)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var manifestMatchesGames = previousByKey.Count == currentKeys.Count &&
            previousByKey.Keys.All(currentKeys.Contains);
        if (previousManifest is null)
        {
            requestedKeys.UnionWith(currentKeys);
        }
        else
        {
            // Roster edits do not dirty existing universes. Retain their shards.
            requestedKeys.UnionWith(currentKeys.Where(key => !previousByKey.ContainsKey(key)));
        }

        if (requestedKeys.Count == 0 && manifestMatchesGames)
        {
            return;
        }

        var preparedPaths = new List<string>();
        var primaryCommitted = false;
        try
        {
            Directory.CreateDirectory(ShardDirectoryPath);
            var nextReferences = new Dictionary<string, OpenTwGameShardReference>(
                previousByKey,
                StringComparer.OrdinalIgnoreCase);
            foreach (var key in requestedKeys.Order(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var game = games[key];
                var fileName = BuildShardFileName(key);
                var shardPath = Path.Combine(ShardDirectoryPath, fileName);
                preparedPaths.Add(shardPath);
                var snapshot = preparedSnapshot?.Key.Equals(key, StringComparison.OrdinalIgnoreCase) == true
                    ? preparedSnapshot
                    : game.CaptureSnapshot();
                await WriteJsonAtomicallyAsync(shardPath, snapshot, cancellationToken);
                nextReferences[key] = new OpenTwGameShardReference(
                    key,
                    Path.GetRelativePath(Path.GetDirectoryName(StatePath)!, shardPath));
            }

            foreach (var removedKey in nextReferences.Keys.Where(key => !currentKeys.Contains(key)).ToArray())
            {
                nextReferences.Remove(removedKey);
            }

            var nextManifest = new OpenTwStateManifest(
                ShardedStateFormat,
                CurrentManifestSchemaVersion,
                _timeProvider.GetUtcNow(),
                nextReferences.Values
                    .OrderBy(shard => shard.Key, StringComparer.OrdinalIgnoreCase)
                    .ToArray());

            string? legacyBackupPath = null;
            if (!preserveBackup && Volatile.Read(ref _primaryKnownUnreadable) == 0 && File.Exists(StatePath))
            {
                if (primaryWasLegacy)
                {
                    legacyBackupPath = BackupPath;
                }
                else if (previousManifest is not null)
                {
                    await WriteJsonAtomicallyAsync(BackupPath, previousManifest, cancellationToken);
                }
            }

            await WriteJsonAtomicallyAsync(StatePath, nextManifest, cancellationToken, legacyBackupPath);
            primaryCommitted = true;
            Volatile.Write(ref _primaryKnownUnreadable, 0);
            var backupManifest = await TryReadManifestAsync(BackupPath, CancellationToken.None);
            try
            {
                if (!File.Exists(BackupPath) || backupManifest is not null)
                    CleanupUnreferencedShards(nextManifest, backupManifest);
            }
            catch (Exception error) when (IsRecoverableLoadError(error))
            {
                // The manifest is already committed; collection must not turn
                // a committed write into a failure for a transactional caller.
            }
        }
        finally
        {
            if (!primaryCommitted)
            {
                // These UUID-named shards were never published by either manifest.
                foreach (var path in preparedPaths) TryDeleteFile(path);
            }
        }
    }

    private static string BuildShardFileName(string key)
    {
        var safeKey = new string(key
            .Select(character => char.IsLetterOrDigit(character) ? character : '_')
            .Take(32)
            .ToArray());
        if (safeKey.Length == 0)
        {
            safeKey = "game";
        }

        var keyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..12]
            .ToLowerInvariant();
        return $"{safeKey}-{keyHash}-{Guid.NewGuid():N}.json";
    }

    private void CleanupUnreferencedShards(
        OpenTwStateManifest primary,
        OpenTwStateManifest? backup)
    {
        if (!Directory.Exists(ShardDirectoryPath))
        {
            return;
        }

        var stateDirectory = Path.GetDirectoryName(StatePath)!;
        var retained = primary.GameShards
            .Concat(backup?.GameShards ?? [])
            .Select(shard => Path.GetFullPath(Path.Combine(stateDirectory, shard.RelativePath)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var path in Directory.EnumerateFiles(ShardDirectoryPath, "*.json"))
            {
                if (!retained.Contains(Path.GetFullPath(path))) TryDeleteFile(path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A later save can retry collection; persistence already committed.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private OpenTwGameLoadResult CreateDemoResult()
    {
        var game = OpenTwGame.CreateDemo(_timeProvider);
        return new OpenTwGameLoadResult(
            new Dictionary<string, OpenTwGame>(StringComparer.OrdinalIgnoreCase)
            {
                [game.Key] = game
            },
            LoadedSnapshot: false,
            UsedBackup: false,
            StatePath);
    }

    internal async Task<IReadOnlyDictionary<string, OpenTwGame>> LoadFileAsync(
        string path,
        CancellationToken cancellationToken)
    {
        return await IsShardedManifestAsync(path, cancellationToken)
            ? await LoadManifestAsync(path, cancellationToken)
            : await LoadPortableSnapshotAsync(path, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<string, OpenTwGame>> LoadManifestAsync(
        string path,
        CancellationToken cancellationToken)
    {
        var manifest = await ReadManifestAsync(path, cancellationToken);
        var manifestDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var games = new Dictionary<string, OpenTwGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var shard in manifest.GameShards)
        {
            var shardPath = Path.GetFullPath(Path.Combine(manifestDirectory, shard.RelativePath));
            var relativePath = Path.GetRelativePath(manifestDirectory, shardPath);
            if (Path.IsPathRooted(shard.RelativePath) || relativePath == ".." ||
                relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidDataException("OpenTW game shard paths must remain within the state directory.");
            await using var stream = OpenSequentialRead(shardPath);
            var snapshot = await JsonSerializer.DeserializeAsync<OpenTwGameSnapshot>(
                stream,
                SerializerOptions,
                cancellationToken)
                ?? throw new InvalidDataException($"OpenTW game shard '{shardPath}' is empty.");
            var game = OpenTwGame.RestoreSnapshot(
                snapshot,
                _timeProvider,
                dailyLogLineLimit: _dailyLogLineLimit);
            if (!game.Key.Equals(shard.Key, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"OpenTW game shard '{shardPath}' contains key '{game.Key}', expected '{shard.Key}'.");
            }
            if (!games.TryAdd(game.Key, game))
            {
                throw new InvalidDataException(
                    $"OpenTW state manifest contains duplicate game key '{game.Key}'.");
            }
        }

        return games;
    }

    private async Task<IReadOnlyDictionary<string, OpenTwGame>> LoadPortableSnapshotAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = OpenSequentialRead(path);
        var snapshot = await JsonSerializer.DeserializeAsync<OpenTwServerSnapshot>(
            stream,
            SerializerOptions,
            cancellationToken)
            ?? throw new InvalidDataException("OpenTW state file contains no snapshot.");
        if (snapshot.SchemaVersion != CurrentServerSnapshotSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported OpenTW server snapshot schema {snapshot.SchemaVersion}; " +
                $"expected {CurrentServerSnapshotSchemaVersion}.");
        }

        if (snapshot.Games is null || snapshot.Games.Count == 0 || snapshot.Games.Any(game => game is null))
        {
            throw new InvalidDataException("OpenTW server snapshot contains no games.");
        }

        var games = new Dictionary<string, OpenTwGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var gameSnapshot in snapshot.Games)
        {
            var game = OpenTwGame.RestoreSnapshot(
                gameSnapshot,
                _timeProvider,
                dailyLogLineLimit: _dailyLogLineLimit);
            if (!games.TryAdd(game.Key, game))
            {
                throw new InvalidDataException(
                    $"OpenTW server snapshot contains duplicate game key '{game.Key}'.");
            }
        }

        return games;
    }

    private async Task<OpenTwStateManifest> ReadManifestAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = OpenSequentialRead(path);
        var manifest = await JsonSerializer.DeserializeAsync<OpenTwStateManifest>(
            stream,
            SerializerOptions,
            cancellationToken)
            ?? throw new InvalidDataException("OpenTW state manifest is empty.");
        if (!string.Equals(manifest.Format, ShardedStateFormat, StringComparison.Ordinal) ||
            manifest.SchemaVersion != CurrentManifestSchemaVersion || manifest.GameShards is null ||
            manifest.GameShards.Any(shard => shard is null ||
                string.IsNullOrWhiteSpace(shard.Key) || string.IsNullOrWhiteSpace(shard.RelativePath)) ||
            manifest.GameShards.Select(shard => shard.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.GameShards.Count)
        {
            throw new InvalidDataException(
                $"Unsupported OpenTW state manifest format or schema in '{path}'.");
        }

        return manifest;
    }

    private async Task<OpenTwStateManifest?> TryReadManifestAsync(
        string path,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path) || !await IsShardedManifestAsync(path, cancellationToken)) return null;
            return await ReadManifestAsync(path, cancellationToken);
        }
        catch (Exception exception) when (IsRecoverableLoadError(exception))
        {
            return null;
        }
    }

    private static async Task<bool> IsShardedManifestAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[Math.Min(4096, checked((int)Math.Min(stream.Length, 4096L)))];
        var bytesRead = await stream.ReadAsync(buffer, cancellationToken);
        return HasManifestFormat(buffer.AsSpan(0, bytesRead));
    }

    private static bool HasManifestFormat(ReadOnlySpan<byte> prefix)
    {
        var reader = new Utf8JsonReader(prefix, isFinalBlock: false, state: default);
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 &&
                string.Equals(reader.GetString(), "Format", StringComparison.OrdinalIgnoreCase))
                return reader.Read() && reader.TokenType == JsonTokenType.String && reader.ValueTextEquals(ShardedStateFormat);
        }
        return false;
    }

    private static FileStream OpenSequentialRead(string path) => new(
        path,
        FileMode.Open,
        FileAccess.Read,
        FileShare.Read,
        bufferSize: 128 * 1024,
        FileOptions.Asynchronous | FileOptions.SequentialScan);

    private static async Task WriteJsonAtomicallyAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken,
        string? backupPath = null)
    {
        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("State path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                BufferSize = 128 * 1024,
                Options = FileOptions.Asynchronous | FileOptions.WriteThrough | FileOptions.SequentialScan
            };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using (var stream = new FileStream(temporaryPath, options))
            {
                await JsonSerializer.SerializeAsync(stream, value, SerializerOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            if (backupPath is null)
                File.Move(temporaryPath, path, overwrite: true);
            else
                File.Replace(temporaryPath, path, backupPath, ignoreMetadataErrors: true);
        }
        finally
        {
            TryDeleteFile(temporaryPath);
        }
    }

    private static bool IsRecoverableLoadError(Exception exception)
    {
        return exception is IOException or JsonException or InvalidDataException or
            NotSupportedException or ArgumentException;
    }

    private static void CleanupStaleTemporaryFiles(string pathPrefix)
    {
        var directory = Directory.Exists(pathPrefix)
            ? pathPrefix
            : Path.GetDirectoryName(pathPrefix);
        if (directory is null || !Directory.Exists(directory))
        {
            return;
        }

        var pattern = Directory.Exists(pathPrefix)
            ? "*.tmp"
            : Path.GetFileName(pathPrefix) + ".*.tmp";
        var staleBefore = DateTime.UtcNow - TimeSpan.FromHours(1);
        foreach (var path in Directory.EnumerateFiles(directory, pattern))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(path) < staleBefore)
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
                // A live writer or a later startup can retry cleanup.
            }
            catch (UnauthorizedAccessException)
            {
                // Persistence remains usable even when cleanup is not permitted.
            }
        }
    }
}
