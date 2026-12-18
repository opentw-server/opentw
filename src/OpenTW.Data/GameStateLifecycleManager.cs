using OpenTW.Core;

namespace OpenTW.Data;

public sealed record OpenTwGameSummary(
    string Key,
    string Name,
    int SectorCount,
    UniverseGenerationSettings? GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices);

public sealed record OpenTwValidatedGameSummary(
    string Key,
    string Name,
    int SectorCount,
    IReadOnlyList<UniverseValidationIssue> Issues)
{
    public bool IsValid => Issues.Count == 0;
}

public sealed record OpenTwStateFileValidation(
    string Path,
    bool Exists,
    bool IsValid,
    IReadOnlyList<OpenTwValidatedGameSummary> Games,
    string? Error);

public sealed record OpenTwStateInspection(
    OpenTwStateFileValidation Primary,
    OpenTwStateFileValidation Backup)
{
    public bool IsValid => Primary.IsValid;
}

public sealed record OpenTwStateBackupResult(
    string SourcePath,
    string BackupPath,
    OpenTwStateFileValidation Validation);

public sealed record OpenTwStateRestoreResult(
    string BackupPath,
    string StatePath,
    string? PreRestoreArchivePath,
    OpenTwStateFileValidation Validation);

public sealed record OpenTwGamePackageResult(
    string Path,
    OpenTwGameSummary Game);

public sealed class GameStateLifecycleManager
{
    private readonly JsonGameStateStore _store;
    private readonly TimeProvider _timeProvider;

    public GameStateLifecycleManager(
        JsonGameStateStore store,
        TimeProvider? timeProvider = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<OpenTwGameSummary>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:list");
        var games = await LoadExistingGamesAsync(requireState: true, cancellationToken);
        return Summarize(games.Values);
    }

    public async Task<OpenTwStateInspection> ValidateAsync(
        CancellationToken cancellationToken = default)
    {
        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:validate");
        return new OpenTwStateInspection(
            await ValidateFileAsync(_store.StatePath, cancellationToken),
            await ValidateFileAsync(_store.BackupPath, cancellationToken));
    }

    public async Task<OpenTwStateBackupResult> BackupAsync(
        string backupPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(backupPath))
        {
            throw new ArgumentException("Backup output path cannot be empty.", nameof(backupPath));
        }

        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:backup");
        var validation = await ValidateFileAsync(_store.StatePath, cancellationToken);
        EnsureValid(validation, "primary state");

        var destinationPath = Path.GetFullPath(backupPath);
        EnsureDistinctOperationalPath(destinationPath);
        if (File.Exists(destinationPath))
        {
            throw new InvalidOperationException(
                $"Backup destination '{destinationPath}' already exists.");
        }

        var games = await _store.LoadFileAsync(_store.StatePath, cancellationToken);
        await _store.WritePortableSnapshotAsync(
            destinationPath,
            games.Values,
            cancellationToken);
        var backupValidation = await ValidateFileAsync(destinationPath, cancellationToken);
        EnsureValid(backupValidation, "new backup");
        return new OpenTwStateBackupResult(
            _store.StatePath,
            destinationPath,
            backupValidation);
    }

    public async Task<OpenTwStateRestoreResult> RestoreBackupAsync(
        CancellationToken cancellationToken = default)
    {
        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:restore-backup");
        var backupValidation = await ValidateFileAsync(_store.BackupPath, cancellationToken);
        EnsureValid(backupValidation, "automatic backup");

        var backupGames = await _store.LoadFileAsync(_store.BackupPath, cancellationToken);
        string? archivePath = null;
        if (File.Exists(_store.StatePath))
        {
            archivePath =
                _store.StatePath +
                ".pre-restore." +
                _timeProvider.GetUtcNow().ToString("yyyyMMddTHHmmssfff") +
                "." +
                Guid.NewGuid().ToString("N")[..8];
            try
            {
                var currentGames = await _store.LoadFileAsync(_store.StatePath, cancellationToken);
                await _store.WritePortableSnapshotAsync(
                    archivePath,
                    currentGames.Values,
                    cancellationToken);
            }
            catch (Exception exception) when (
                exception is IOException or InvalidDataException or System.Text.Json.JsonException or
                    NotSupportedException or ArgumentException)
            {
                await CopyFileAtomicallyAsync(
                    _store.StatePath,
                    archivePath,
                    overwrite: false,
                    cancellationToken);
            }

        }

        await _store.RestorePrimaryAsync(backupGames.Values, cancellationToken);
        var restoredValidation = await ValidateFileAsync(_store.StatePath, cancellationToken);
        EnsureValid(restoredValidation, "restored state");
        return new OpenTwStateRestoreResult(
            _store.BackupPath,
            _store.StatePath,
            archivePath,
            restoredValidation);
    }

    public async Task<OpenTwGameSummary> CreateAsync(
        string key,
        string name,
        UniverseGenerationSettings settings,
        GameplayRuleSettings? gameplayRules = null,
        RefitPriceSettings? refitPrices = null,
        CancellationToken cancellationToken = default)
    {
        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:create");
        var games = await LoadExistingGamesAsync(requireState: false, cancellationToken);
        if (games.ContainsKey(key))
        {
            throw new InvalidOperationException(
                $"Game key '{key}' already exists. Use rebang to replace it explicitly.");
        }

        var game = OpenTwGame.CreateGenerated(
            key,
            name,
            settings,
            _timeProvider,
            refitPrices: refitPrices,
            gameplayRules: gameplayRules);
        games.Add(game.Key, game);
        await _store.SaveAsync(games.Values, cancellationToken);
        return Summarize(game);
    }

    public async Task<OpenTwGameSummary> RebangAsync(
        string key,
        string? name,
        UniverseGenerationSettings settings,
        GameplayRuleSettings? gameplayRules = null,
        RefitPriceSettings? refitPrices = null,
        CancellationToken cancellationToken = default)
    {
        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:rebang");
        var games = await LoadExistingGamesAsync(requireState: true, cancellationToken);
        if (!games.TryGetValue(key, out var existing))
        {
            throw new InvalidOperationException(
                $"Game key '{key}' does not exist. Use create to add it.");
        }

        var replacementRules = (gameplayRules ?? existing.GameplayRules) with
        {
            ClosedGame = true,
            AccessSchedule = [new(0, GameAccessMode.Closed)],
            GameOpeningAtUtc = null,
            TruceDurationMinutes = 0
        };
        var replacement = OpenTwGame.CreateGenerated(
            existing.Key,
            string.IsNullOrWhiteSpace(name) ? existing.Name : name,
            settings,
            _timeProvider,
            refitPrices: refitPrices ?? existing.RefitPrices,
            gameplayRules: replacementRules);
        replacement.ConfigureUndergroundPassword(existing.UndergroundPassword);
        games[existing.Key] = replacement;
        await _store.SaveAsync(games.Values, cancellationToken);
        return Summarize(replacement);
    }

    public async Task<OpenTwGameSummary> ResetAsync(
        string key,
        CancellationToken cancellationToken = default)
    {
        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:reset");
        var games = await LoadExistingGamesAsync(requireState: true, cancellationToken);
        if (!games.TryGetValue(key, out var existing))
        {
            throw new InvalidOperationException($"Game key '{key}' does not exist.");
        }

        if (existing.GenerationSettings is null)
        {
            throw new InvalidOperationException(
                $"Game '{key}' has no stored generation settings. Use rebang with explicit settings.");
        }

        var replacement = OpenTwGame.CreateGenerated(
            existing.Key,
            existing.Name,
            existing.GenerationSettings,
            _timeProvider,
            refitPrices: existing.RefitPrices,
            gameplayRules: existing.GameplayRules);
        replacement.ConfigureUndergroundPassword(existing.UndergroundPassword);
        games[existing.Key] = replacement;
        await _store.SaveAsync(games.Values, cancellationToken);
        return Summarize(replacement);
    }

    public async Task<OpenTwGameSummary> ConfigureRulesAsync(
        string key,
        GameplayRuleOverrides overrides,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        if (!overrides.HasValues)
        {
            throw new ArgumentException(
                "At least one gameplay rule override is required.",
                nameof(overrides));
        }

        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:configure-rules");
        var games = await LoadExistingGamesAsync(requireState: true, cancellationToken);
        if (!games.TryGetValue(key, out var existing))
        {
            throw new InvalidOperationException($"Game key '{key}' does not exist.");
        }

        var updatedRules = overrides.ApplyTo(existing.GameplayRules);
        var replacement = OpenTwGameSettingsEditor.Update(
            existing,
            name: null,
            updatedRules,
            _timeProvider);
        if (ReferenceEquals(replacement, existing))
        {
            return Summarize(existing);
        }

        games[key] = replacement;
        await _store.SaveAsync(games.Values, cancellationToken);
        return Summarize(replacement);
    }

    public async Task<OpenTwGameSummary> ConfigureRefitPricesAsync(
        string key,
        RefitPriceOverrides overrides,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        if (!overrides.HasValues)
        {
            throw new ArgumentException(
                "At least one refit price override is required.",
                nameof(overrides));
        }

        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:configure-prices");
        var games = await LoadExistingGamesAsync(requireState: true, cancellationToken);
        if (!games.TryGetValue(key, out var existing))
        {
            throw new InvalidOperationException($"Game key '{key}' does not exist.");
        }

        var updatedPrices = overrides.ApplyTo(existing.RefitPrices);
        var replacement = OpenTwGameSettingsEditor.Update(
            existing,
            name: null,
            existing.GenerationSettings,
            existing.GameplayRules,
            updatedPrices,
            _timeProvider);
        if (ReferenceEquals(replacement, existing))
        {
            return Summarize(existing);
        }

        games[key] = replacement;
        await _store.SaveAsync(games.Values, cancellationToken);
        return Summarize(replacement);
    }

    public async Task<OpenTwGamePackageResult> ExportGameAsync(
        string key,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Export output path cannot be empty.", nameof(outputPath));
        }

        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:export-game");
        var games = await LoadExistingGamesAsync(requireState: true, cancellationToken);
        if (!games.TryGetValue(key, out var game))
        {
            throw new InvalidOperationException($"Game key '{key}' does not exist.");
        }

        var destinationPath = Path.GetFullPath(outputPath);
        if (!Path.GetExtension(destinationPath).Equals(
                OpenTwGamePackageCodec.FileExtension,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"OpenTW edit exports must use the '{OpenTwGamePackageCodec.FileExtension}' extension.",
                nameof(outputPath));
        }

        EnsureDistinctOperationalPath(destinationPath);
        if (File.Exists(destinationPath))
        {
            throw new InvalidOperationException(
                $"Export destination '{destinationPath}' already exists.");
        }

        var directory = Path.GetDirectoryName(destinationPath)
            ?? throw new InvalidOperationException("Export path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath =
            destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var fileOptions = PrivateWriteOptions();
        try
        {
            await using (var stream = new FileStream(temporaryPath, fileOptions))
            {
                await OpenTwGamePackageCodec.WriteAsync(
                    stream,
                    game,
                    _timeProvider,
                    cancellationToken: cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, destinationPath);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }

        return new OpenTwGamePackageResult(destinationPath, Summarize(game));
    }

    public async Task<OpenTwGamePackageResult> ImportGameAsync(
        string inputPath,
        string? key = null,
        string? name = null,
        bool replace = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            throw new ArgumentException("Import input path cannot be empty.", nameof(inputPath));
        }

        using var lease = StateFileLease.Acquire(_store.StatePath, "admin:import-game");
        var sourcePath = Path.GetFullPath(inputPath);
        await using var stream = new FileStream(
            sourcePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 64 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var imported = await OpenTwGamePackageCodec.ReadImportAsync(
            stream,
            key,
            name,
            _timeProvider,
            cancellationToken);

        var games = await LoadExistingGamesAsync(requireState: false, cancellationToken);
        if (games.ContainsKey(imported.Key) && !replace)
        {
            throw new InvalidOperationException(
                $"Game key '{imported.Key}' already exists. Use --replace true explicitly.");
        }

        games[imported.Key] = imported;
        await _store.SaveAsync(games.Values, cancellationToken);
        return new OpenTwGamePackageResult(sourcePath, Summarize(imported));
    }

    private async Task<Dictionary<string, OpenTwGame>> LoadExistingGamesAsync(
        bool requireState,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(_store.StatePath))
        {
            if (requireState)
            {
                throw new InvalidOperationException(
                    $"OpenTW state file '{_store.StatePath}' does not exist.");
            }

            return new Dictionary<string, OpenTwGame>(StringComparer.OrdinalIgnoreCase);
        }

        var loadResult = await _store.LoadOrCreateDemoAsync(cancellationToken);
        return new Dictionary<string, OpenTwGame>(
            loadResult.Games,
            StringComparer.OrdinalIgnoreCase);
    }

    private async Task<OpenTwStateFileValidation> ValidateFileAsync(
        string path,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return new OpenTwStateFileValidation(
                path,
                Exists: false,
                IsValid: false,
                Games: [],
                Error: "File does not exist.");
        }

        try
        {
            var games = await _store.LoadFileAsync(path, cancellationToken);
            var summaries = games.Values
                .OrderBy(game => game.Key, StringComparer.OrdinalIgnoreCase)
                .Select(game =>
                {
                    var validation = UniverseValidator.Validate(game);
                    return new OpenTwValidatedGameSummary(
                        game.Key,
                        game.Name,
                        game.CaptureSnapshot().Sectors.Count,
                        validation.Issues);
                })
                .ToArray();
            return new OpenTwStateFileValidation(
                path,
                Exists: true,
                IsValid: summaries.All(summary => summary.IsValid),
                summaries,
                Error: null);
        }
        catch (Exception exception) when (
            exception is IOException or InvalidDataException or System.Text.Json.JsonException or
                NotSupportedException or ArgumentException)
        {
            return new OpenTwStateFileValidation(
                path,
                Exists: true,
                IsValid: false,
                Games: [],
                Error: exception.Message);
        }
    }

    private void EnsureDistinctOperationalPath(string path)
    {
        if (path.Equals(_store.StatePath, StringComparison.OrdinalIgnoreCase) ||
            path.Equals(_store.BackupPath, StringComparison.OrdinalIgnoreCase) ||
            path.Equals(_store.BackupRestoreMarkerPath, StringComparison.OrdinalIgnoreCase) ||
            path.Equals(_store.StatePath + ".lock", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Destination must differ from the primary, automatic backup, restore marker, and lock paths.");
        }
    }

    private static void EnsureValid(OpenTwStateFileValidation validation, string description)
    {
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(
                $"Cannot use {description} '{validation.Path}': " +
                (validation.Error ?? "universe validation failed."));
        }
    }

    private static async Task CopyFileAtomicallyAsync(
        string sourcePath,
        string destinationPath,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(destinationPath)
            ?? throw new InvalidOperationException("Destination path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var source = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var destination = new FileStream(temporaryPath, PrivateWriteOptions()))
            {
                await source.CopyToAsync(destination, cancellationToken);
                await destination.FlushAsync(cancellationToken);
                destination.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, destinationPath, overwrite);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private static IReadOnlyList<OpenTwGameSummary> Summarize(
        IEnumerable<OpenTwGame> games)
    {
        return games
            .OrderBy(game => game.Key, StringComparer.OrdinalIgnoreCase)
            .Select(Summarize)
            .ToArray();
    }

    private static OpenTwGameSummary Summarize(OpenTwGame game)
    {
        return new OpenTwGameSummary(
            game.Key,
            game.Name,
            game.CaptureSnapshot().Sectors.Count,
            game.GenerationSettings,
            game.GameplayRules,
            game.RefitPrices);
    }

    private static FileStreamOptions PrivateWriteOptions()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 64 * 1024,
            Options = FileOptions.Asynchronous | FileOptions.WriteThrough
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return options;
    }
}
