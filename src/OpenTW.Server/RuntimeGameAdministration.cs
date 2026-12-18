using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using OpenTW.Core;
using OpenTW.Data;

namespace OpenTW.Server;

internal sealed record AdminGameSummary(
    string Key,
    string Name,
    string Description,
    int SectorCount,
    int OnlinePlayers,
    UniverseGenerationSettings? GenerationSettings,
    IReadOnlyList<AlienRaceDefinition> AlienRaces,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices,
    bool UndergroundPasswordConfigured,
    long Revision);

internal sealed record AdminGameConfiguration(
    string Key,
    string Name,
    UniverseGenerationSettings GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings? RefitPrices = null,
    string? UndergroundPassword = null,
    string Description = "");

internal sealed record AdminGameSettingsUpdate(
    string Name,
    UniverseGenerationSettings? GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings? RefitPrices = null,
    string? UndergroundPassword = null,
    string Description = "");

internal sealed record AdminTavernWallClearResult(
    string Key,
    int RemovedPosts,
    long Revision);

internal sealed record AdminObserverEligibilityResult(
    string Key,
    IReadOnlyList<string> AccountNames,
    long Revision);

internal sealed partial class RuntimeGameAdministration
{
    public const int MaximumGames = 100;

    private readonly ConcurrentDictionary<string, OpenTwGame> _games;
    private readonly GameStateSaveCoordinator _saveCoordinator;
    private readonly AdminSessionRegistry _sessions;
    private readonly AdminControlStore _controlStore;
    private readonly SemaphoreSlim _mutationLock = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private readonly int _dailyLogLineLimit;
    private readonly ConcurrentDictionary<Guid, Channel<byte>> _subscribers = [];

    public RuntimeGameAdministration(
        ConcurrentDictionary<string, OpenTwGame> games,
        GameStateSaveCoordinator saveCoordinator,
        AdminSessionRegistry sessions,
        AdminControlStore controlStore,
        TimeProvider? timeProvider = null,
        int dailyLogLineLimit = OpenTwGame.DefaultDailyLogLineLimit)
    {
        _games = games;
        _saveCoordinator = saveCoordinator;
        _sessions = sessions;
        _controlStore = controlStore;
        _timeProvider = timeProvider ?? TimeProvider.System;
        if (dailyLogLineLimit is < 1 or > OpenTwGame.MaximumDailyLogLineLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(dailyLogLineLimit));
        }

        _dailyLogLineLimit = dailyLogLineLimit;
    }

    public IReadOnlyList<AdminGameSummary> List()
    {
        return _games.Values
            .OrderBy(game => game.Key, StringComparer.OrdinalIgnoreCase)
            .Select(Summarize)
            .ToArray();
    }

    public IReadOnlyList<OpenTwGameRankingSnapshot> ListRankings(
        Func<string, bool> canManageGame)
    {
        ArgumentNullException.ThrowIfNull(canManageGame);
        return _games.Values
            .Where(game => canManageGame(game.Key))
            .OrderBy(game => game.Key, StringComparer.OrdinalIgnoreCase)
            .Select(game => game.CaptureRankings())
            .Where(ranking =>
                ranking.AccessMode != GameAccessMode.Closed &&
                ranking.Players.Count > 0)
            .ToArray();
    }

    public long OldestEventSequence => _controlStore.OldestEventSequence;

    public async Task PublishSystemEventAsync(
        string type,
        string? key,
        object? payload,
        CancellationToken cancellationToken = default)
    {
        var item = await _controlStore.RecordEventAsync(
            type,
            key,
            key is null ? 0 : _controlStore.GetRevision(key),
            payload,
            cancellationToken);
        Publish(item);
    }

    public async IAsyncEnumerable<AdminRuntimeEvent> Subscribe(
        long afterSequence,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<byte>(
            new BoundedChannelOptions(1)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false
            });
        _subscribers[id] = channel;
        try
        {
            var deliveredSequence = afterSequence;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Publications can be reordered or coalesced. The committed
                // journal, not the wake queue, owns event order and replay.
                foreach (var item in _controlStore.GetEventsAfter(deliveredSequence))
                {
                    if (deliveredSequence > 0 && item.Sequence > deliveredSequence + 1)
                    {
                        deliveredSequence = item.Sequence - 1;
                        yield return new AdminRuntimeEvent(
                            deliveredSequence.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            deliveredSequence, "stream.gap", null, 0, _timeProvider.GetUtcNow(),
                            JsonSerializer.SerializeToElement(new
                            {
                                refreshRequired = true,
                                oldestAvailableSequence = item.Sequence
                            }));
                    }
                    deliveredSequence = item.Sequence;
                    yield return item;
                }
                await channel.Reader.ReadAsync(cancellationToken);
            }
        }
        finally
        {
            _subscribers.TryRemove(id, out _);
        }
    }

    public OpenTwGame GetForExport(string key)
    {
        return GetExisting(key);
    }

    internal (OpenTwGame Game, OpenTwConfigurationSnapshot Configuration, long Revision)
        CaptureVersionedConfiguration(string key)
    {
        while (true)
        {
            var game = GetExisting(key);
            var revision = _controlStore.GetRevision(key);
            var captured = game.CaptureConfiguration(includeSecrets: true);
            AssertNoPendingConfiguration(key);
            // A writer applies settings before committing its new revision. Do
            // not label an older capture with a revision committed afterward.
            if (revision == _controlStore.GetRevision(key) &&
                _games.TryGetValue(key, out var current) && ReferenceEquals(current, game))
                return (game, captured, revision);
        }
    }

    public bool ContainsGame(string key) => _games.ContainsKey(key);

    private IDisposable BeginTargetMaintenance(string key)
    {
        var maintenance = _sessions.BeginGameMaintenance(key);
        if (_sessions.CountForGame(key) == 0) return maintenance;
        maintenance.Dispose();
        throw new InvalidOperationException(
            $"Game '{key}' requires its target-game sessions to disconnect. " +
            "Other games may remain connected; use a queued operation to wait or disconnect the target sessions.");
    }

    public async Task<AdminGameSummary> CreateAsync(
        AdminGameConfiguration configuration,
        CancellationToken cancellationToken,
        string actor = "legacy-admin",
        string? operationId = null,
        bool requireGameMaintenance = true)
    {
        ValidateConfiguration(configuration);
        configuration = JsonSerializer.Deserialize<AdminGameConfiguration>(JsonSerializer.SerializeToUtf8Bytes(configuration))!;
        return await MutateAsync(
            () =>
            {
                AssertNoPendingConfiguration(configuration.Key);
                if (_games.Count >= MaximumGames)
                {
                    throw new InvalidOperationException(
                        $"OpenTW supports at most {MaximumGames} games in this runtime.");
                }

                if (_games.ContainsKey(configuration.Key))
                {
                    throw new InvalidOperationException(
                        $"Game key '{configuration.Key}' already exists.");
                }

                var game = OpenTwGame.CreateGenerated(
                    configuration.Key,
                    configuration.Name,
                    configuration.GenerationSettings,
                    _timeProvider,
                    refitPrices: configuration.RefitPrices,
                    gameplayRules: configuration.GameplayRules);
                game.ConfigureDescription(configuration.Description);
                ApplyOperationalSettings(game);
                game.ConfigureUndergroundPassword(
                    configuration.UndergroundPassword ?? OpenTwGame.DefaultUndergroundPassword);
                game.EnsureAlienTraders();
                return game;
            },
            cancellationToken,
            "game.created",
            actor,
            ["configuration"],
            operationId,
            requireGameMaintenance ? configuration.Key : null);
    }

    public async Task<AdminGameSummary> UpdateSettingsAsync(
        string key,
        AdminGameSettingsUpdate update,
        CancellationToken cancellationToken,
        string actor = "legacy-admin",
        IReadOnlyList<string>? changedPaths = null,
        long? expectedRevision = null)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (string.IsNullOrWhiteSpace(update.Name))
        {
            throw new ArgumentException("Game name cannot be empty.", nameof(update));
        }

        update.GenerationSettings?.Validate();
        ArgumentNullException.ThrowIfNull(update.GameplayRules);
        update.GameplayRules.Validate();
        if (update.UndergroundPassword is not null)
        {
            ValidateUndergroundPassword(update.UndergroundPassword);
        }
        update = JsonSerializer.Deserialize<AdminGameSettingsUpdate>(JsonSerializer.SerializeToUtf8Bytes(update))!;
        changedPaths = changedPaths is null ? null : Array.AsReadOnly(changedPaths.ToArray());
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            if (expectedRevision is { } expected)
            {
                var currentRevision = _controlStore.GetRevision(key);
                if (expected != currentRevision)
                    throw new AdminRevisionConflictException(key, expected, currentRevision,
                        _controlStore.ChangedPathsSince(key, expected));
            }
            var existing = GetExisting(key);
            var current = existing.CaptureConfiguration(includeSecrets: true);
            // The recovery intent must refer to an identity that survives a
            // restart, including a new demo or a migrated legacy snapshot.
            await _saveCoordinator.FlushAsync(existing.Key, cancellationToken);
            var pending = await _controlStore.BeginConfigurationAsync(new(
                Guid.NewGuid().ToString("N"), key, existing.UniverseId, actor,
                changedPaths ?? ["configuration"], update with
                {
                    GenerationSettings = update.GenerationSettings ?? current.GenerationSettings,
                    RefitPrices = update.RefitPrices ?? current.RefitPrices,
                    UndergroundPassword = update.UndergroundPassword ?? current.UndergroundPassword
                }), cancellationToken);
            await ApplyPendingConfigurationAsync(pending, cancellationToken);
            return Summarize(existing);
        }
        finally
        {
            _mutationLock.Release();
        }
    }

    public async Task RecoverPendingAdministrationAsync(CancellationToken cancellationToken)
    {
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            foreach (var pending in _controlStore.GetPendingActions())
            {
                try { await ApplyPendingActionAsync(pending, cancellationToken); }
                catch (Exception error) when ((error is ArgumentException or InvalidOperationException or KeyNotFoundException) &&
                    !_controlStore.HasPendingGameMutation(pending.GameKey))
                {
                    Console.Error.WriteLine($"OpenTW discarded invalid pending administration action {pending.Action.Id} for game '{pending.GameKey}'.");
                }
            }
            foreach (var pending in _controlStore.GetPendingConfigurations())
            {
                try { await ApplyPendingConfigurationAsync(pending, cancellationToken); }
                catch (ArgumentException) when (!_controlStore.HasPendingConfiguration(pending.GameKey))
                {
                    Console.Error.WriteLine($"OpenTW discarded invalid pending configuration {pending.Id} for game '{pending.GameKey}'.");
                }
            }
        }
        finally { _mutationLock.Release(); }
    }

    private async Task ApplyPendingConfigurationAsync(AdminPendingConfiguration pending,
        CancellationToken cancellationToken)
    {
        if (!_games.TryGetValue(pending.GameKey, out var game) || game.UniverseId != pending.UniverseId)
            throw new InvalidDataException($"Pending configuration for game '{pending.GameKey}' does not match its universe. Recovery is required before administration can continue.");
        OpenTwConfigurationTransition transition;
        try
        {
            var update = pending.Update;
            transition = game.ApplyConfigurationLive(update.Name, update.GenerationSettings,
                update.GameplayRules, update.RefitPrices!, update.UndergroundPassword!, update.Description);
        }
        catch (ArgumentException)
        {
            // Live configuration validates before mutating the game. Invalid
            // proposals can be abandoned; storage failures retain their intent.
            await _controlStore.AbortConfigurationAsync(pending.Id, cancellationToken);
            throw;
        }
        ApplyOperationalSettings(game);
        await _saveCoordinator.FlushAsync(game.Key, cancellationToken);
        var committed = await _controlStore.CompleteConfigurationAsync(pending.Id, transition.Effects, cancellationToken);
        Publish(committed.Event);
    }

    private async Task<(AdministrativeGameActionReceipt Receipt, AdminMutationRecord Mutation)> ApplyPendingActionAsync(
        AdminPendingGameAction pending, CancellationToken cancellationToken)
    {
        if (!_games.TryGetValue(pending.GameKey, out var game) || game.UniverseId != pending.UniverseId)
            throw new InvalidDataException($"Pending administration action for game '{pending.GameKey}' does not match its universe. Recovery is required before administration can continue.");
        AdministrativeGameActionReceipt receipt;
        try { receipt = game.ApplyAdministrativeAction(pending.Action); }
        catch (AdministrativeGameActionRejectedException error)
        {
            await _controlStore.AbortActionAsync(pending.Action.Id, cancellationToken);
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException!).Throw();
            throw;
        }
        catch (ArgumentException)
        {
            await _controlStore.AbortActionAsync(pending.Action.Id, cancellationToken);
            throw;
        }
        _saveCoordinator.RequestSave(game.Key);
        await _saveCoordinator.FlushAsync(game.Key, cancellationToken);
        var mutation = await _controlStore.CompleteActionAsync(receipt, cancellationToken);
        Publish(mutation.Event);
        return (receipt, mutation);
    }

    public async Task<AdminGameSummary> RebangAsync(
        string key,
        AdminGameConfiguration configuration,
        string confirmation,
        CancellationToken cancellationToken,
        string actor = "legacy-admin",
        string? operationId = null,
        bool requireGameMaintenance = true)
    {
        Confirm(key, confirmation);
        ValidateConfiguration(configuration);
        configuration = JsonSerializer.Deserialize<AdminGameConfiguration>(JsonSerializer.SerializeToUtf8Bytes(configuration))!;
        configuration = configuration with
        {
            GameplayRules = configuration.GameplayRules with
            {
                ClosedGame = true,
                AccessSchedule = [new(0, GameAccessMode.Closed)],
                GameOpeningAtUtc = null,
                TruceDurationMinutes = 0
            }
        };
        ValidateConfiguration(configuration);
        if (!key.Equals(configuration.Key, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "The route key and configuration key must match.",
                nameof(configuration));
        }

        return await MutateAsync(
            () =>
            {
                var existing = GetExisting(key);
                var replacement = OpenTwGame.CreateGenerated(
                    existing.Key,
                    configuration.Name,
                    configuration.GenerationSettings,
                    _timeProvider,
                    refitPrices: configuration.RefitPrices ?? existing.RefitPrices,
                    gameplayRules: configuration.GameplayRules);
                ApplyOperationalSettings(replacement);
                replacement.ConfigureDescription(configuration.Description);
                replacement.ConfigureUndergroundPassword(
                    configuration.UndergroundPassword ?? existing.UndergroundPassword);
                replacement.EnsureAlienTraders();
                return replacement;
            },
            cancellationToken,
            "game.rebanged",
            actor,
            ["universe", "players", "configuration"],
            operationId,
            requireGameMaintenance ? key : null);
    }

    public async Task<AdminGameSummary> ResetAsync(
        string key,
        string confirmation,
        CancellationToken cancellationToken,
        string actor = "legacy-admin",
        string? operationId = null,
        bool requireGameMaintenance = true)
    {
        Confirm(key, confirmation);
        return await MutateAsync(
            () =>
            {
                var existing = GetExisting(key);
                if (existing.GenerationSettings is null)
                {
                    throw new InvalidOperationException(
                        $"Game '{key}' has no stored generation settings. Rebang it first.");
                }

                var replacement = OpenTwGame.CreateGenerated(
                    existing.Key,
                    existing.Name,
                    existing.GenerationSettings,
                    _timeProvider,
                    refitPrices: existing.RefitPrices,
                    gameplayRules: existing.GameplayRules);
                ApplyOperationalSettings(replacement);
                replacement.ConfigureDescription(existing.Description);
                replacement.ConfigureUndergroundPassword(existing.UndergroundPassword);
                replacement.EnsureAlienTraders();
                return replacement;
            },
            cancellationToken,
            "game.started-over",
            actor,
            ["universe", "players"],
            operationId,
            requireGameMaintenance ? key : null);
    }

    public async Task<AdminGameSummary> RemoveAsync(
        string key,
        string confirmation,
        CancellationToken cancellationToken,
        string actor = "legacy-admin",
        string? operationId = null,
        bool requireGameMaintenance = true)
    {
        Confirm(key, confirmation);
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            using var maintenance = requireGameMaintenance
                ? BeginTargetMaintenance(key)
                : null;
            var existing = GetExisting(key);
            var summary = Summarize(existing);
            if (!_games.TryRemove(key, out var removed))
            {
                throw new InvalidOperationException(
                    $"Game key '{key}' was removed concurrently.");
            }

            try
            {
                // Supplying the removed key forces the persisted game roster to be
                // rewritten even though that key is no longer in the runtime map.
                await _saveCoordinator.FlushAsync(key, cancellationToken);
            }
            catch
            {
                _games.TryAdd(key, removed);
                throw;
            }

            await RecordGameRemovalAsync(key, summary.Name, actor, operationId, cancellationToken);
            return summary;
        }
        finally
        {
            _mutationLock.Release();
        }
    }

    internal async Task RecordGameRemovalAsync(string key, string name, string actor,
        string? operationId, CancellationToken cancellationToken)
    {
        if (operationId is not null && _controlStore.WasOperationSuccessful(operationId)) return;
        var mutation = await _controlStore.RecordMutationAsync(
            actor, "game.removed", key, ["game-slot", "configuration", "universe", "players"],
            "game.removed", new { key, name }, operationId, cancellationToken);
        Publish(mutation.Event);
    }

    public async Task<AdminGameSummary> ImportAsync(
        OpenTwGame imported,
        bool replace,
        string? confirmation,
        CancellationToken cancellationToken,
        string actor = "legacy-admin",
        string? operationId = null,
        bool requireGameMaintenance = true)
    {
        ArgumentNullException.ThrowIfNull(imported);
        return await MutateAsync(
            () =>
            {
                AssertNoPendingConfiguration(imported.Key);
                var exists = _games.ContainsKey(imported.Key);
                if (exists && !replace)
                {
                    throw new InvalidOperationException(
                        $"Game key '{imported.Key}' already exists.");
                }

                if (exists)
                {
                    Confirm(imported.Key, confirmation ?? string.Empty);
                }
                else if (_games.Count >= MaximumGames)
                {
                    throw new InvalidOperationException(
                        $"OpenTW supports at most {MaximumGames} games in this runtime.");
                }

                ApplyOperationalSettings(imported);
                return imported;
            },
            cancellationToken,
            "game.imported",
            actor,
            ["configuration", "universe"],
            operationId,
            requireGameMaintenance ? imported.Key : null);
    }

    public async Task<AdminTavernWallClearResult> ClearTavernBathroomWallAsync(
        string key,
        string confirmation,
        CancellationToken cancellationToken,
        string actor = "legacy-admin")
    {
        Confirm(key, confirmation);
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            var game = GetExisting(key);
            await _saveCoordinator.FlushAsync(game.Key, cancellationToken);
            var pending = await _controlStore.BeginActionAsync(new(game.Key, game.UniverseId, actor,
                new(Guid.NewGuid(), AdministrativeGameActionKind.ClearTavernWall)), cancellationToken);
            var result = await ApplyPendingActionAsync(pending, cancellationToken);
            return new AdminTavernWallClearResult(game.Key, result.Receipt.RemovedPosts, result.Mutation.Revision);
        }
        finally
        {
            _mutationLock.Release();
        }
    }

    public AdminObserverEligibilityResult GetObserverEligibility(string key)
    {
        for (var attempt = 0; attempt < 16; attempt++)
        {
            var revision = _controlStore.GetRevision(key);
            var game = GetExisting(key);
            var accounts = game.ObserverEligibleAccountNames;
            AssertNoPendingConfiguration(key);
            if (_controlStore.GetRevision(key) == revision && _games.TryGetValue(key, out var current) && ReferenceEquals(current, game))
                return new(game.Key, accounts, revision);
        }
        throw new InvalidOperationException("Observer eligibility changed repeatedly during capture. Reload and try again.");
    }

    public async Task<AdminObserverEligibilityResult> SetObserverEligibilityAsync(
        string key,
        string accountName,
        bool enabled,
        CancellationToken cancellationToken,
        string actor = "legacy-admin")
    {
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            var game = GetExisting(key);
            var action = new AdministrativeGameAction(Guid.NewGuid(), AdministrativeGameActionKind.SetObserverEligibility, accountName, enabled);
            OpenTwGame.ValidateAdministrativeAction(action);
            await _saveCoordinator.FlushAsync(game.Key, cancellationToken);
            var pending = await _controlStore.BeginActionAsync(new(game.Key, game.UniverseId, actor, action), cancellationToken);
            var result = await ApplyPendingActionAsync(pending, cancellationToken);
            return new AdminObserverEligibilityResult(
                game.Key,
                game.ObserverEligibleAccountNames,
                result.Mutation.Revision);
        }
        finally
        {
            _mutationLock.Release();
        }
    }

    private async Task<AdminGameSummary> MutateAsync(
        Func<OpenTwGame> mutation,
        CancellationToken cancellationToken,
        string eventType,
        string actor,
        IReadOnlyList<string> changedPaths,
        string? operationId = null,
        string? maintenanceGameKey = null)
    {
        await _mutationLock.WaitAsync(cancellationToken);
        try
        {
            using var maintenance = maintenanceGameKey is not null
                ? BeginTargetMaintenance(maintenanceGameKey)
                : null;
            var game = mutation();
            game.SetRosterOperationId(operationId);
            await _saveCoordinator.CommitRosterReplacementAsync(game, () => _games[game.Key] = game, cancellationToken);
            await RecordRosterMutationAsync(game.Key, eventType, changedPaths, actor, operationId, cancellationToken);
            return Summarize(game);
        }
        finally
        {
            _mutationLock.Release();
        }
    }

    internal async Task RecordRosterMutationAsync(string key, string eventType,
        IReadOnlyList<string> changedPaths, string actor, string? operationId, CancellationToken cancellationToken)
    {
        if (operationId is not null && _controlStore.WasOperationSuccessful(operationId)) return;
        var mutation = await _controlStore.RecordMutationAsync(actor, eventType, key, changedPaths,
            eventType, new { }, operationId, cancellationToken);
        Publish(mutation.Event);
    }

    private OpenTwGame GetExisting(string key)
    {
        AssertNoPendingConfiguration(key);
        if (!_games.TryGetValue(key, out var game))
        {
            throw new KeyNotFoundException($"Game key '{key}' does not exist.");
        }

        return game;
    }

    private void AssertNoPendingConfiguration(string key)
    {
        if (_controlStore.HasPendingGameMutation(key))
            throw new InvalidOperationException($"Game '{key}' has an administration change awaiting durable recovery. Retry after recovery completes.");
    }

    private void ApplyOperationalSettings(OpenTwGame game)
    {
        game.RequireExternCheckpoint();
        game.ConfigureDailyLogLineLimit(_dailyLogLineLimit);
    }

    internal static void ValidateConfiguration(AdminGameConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (string.IsNullOrWhiteSpace(configuration.Key))
        {
            throw new ArgumentException("Game key cannot be empty.", nameof(configuration));
        }

        if (string.IsNullOrWhiteSpace(configuration.Name))
        {
            throw new ArgumentException("Game name cannot be empty.", nameof(configuration));
        }

        ArgumentNullException.ThrowIfNull(configuration.GenerationSettings);
        ArgumentNullException.ThrowIfNull(configuration.GameplayRules);
        configuration.GenerationSettings.Validate();
        configuration.GameplayRules.Validate();
        configuration.RefitPrices?.Validate();
        if (configuration.UndergroundPassword is not null)
        {
            ValidateUndergroundPassword(configuration.UndergroundPassword);
        }
    }

    private static void ValidateUndergroundPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) ||
            password.Trim().Length > 25 ||
            password.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Underground password must contain 1 to 25 printable characters.");
        }
    }

    private static void Confirm(string key, string confirmation)
    {
        if (!key.Equals(confirmation?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"Confirmation must exactly match game key '{key}'.",
                nameof(confirmation));
        }
    }

    internal void Publish(AdminRuntimeEvent item)
    {
        foreach (var subscriber in _subscribers.Values)
        {
            subscriber.Writer.TryWrite(1);
        }
    }

    private AdminGameSummary Summarize(OpenTwGame game)
    {
        var (current, captured, revision) = CaptureVersionedConfiguration(game.Key);
        return new AdminGameSummary(
            captured.Key,
            captured.Name,
            captured.Description,
            current.SectorCount,
            current.OnlineCount,
            captured.GenerationSettings,
            captured.AlienRaces,
            captured.GameplayRules,
            captured.RefitPrices,
            !string.IsNullOrEmpty(captured.UndergroundPassword),
            revision);
    }
}
