using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTW.Core;

namespace OpenTW.Server;

internal sealed record AdminAuditEntry(
    string Id,
    DateTimeOffset OccurredAtUtc,
    string Actor,
    string Action,
    string? GameKey,
    long Revision,
    IReadOnlyList<string> ChangedPaths,
    string Outcome,
    string? OperationId = null,
    string? Message = null);

internal sealed record AdminRuntimeEvent(
    string Id,
    long Sequence,
    string Type,
    string? GameKey,
    long Revision,
    DateTimeOffset OccurredAtUtc,
    JsonElement Payload);

internal enum AdminOperationKind
{
    Create,
    Rebang,
    StartOver,
    Remove,
    Import
}

internal enum AdminOperationStatus
{
    Queued,
    WaitingForSchedule,
    WaitingForSessions,
    Snapshotting,
    Validating,
    Generating,
    Saving,
    Completed,
    Failed,
    Canceled
}

internal enum AdminOperationTiming
{
    Now,
    WhenEmpty,
    MaintenanceWindow
}

internal sealed record AdminOperationRecord(
    string Id,
    AdminOperationKind Kind,
    string? GameKey,
    string Actor,
    AdminOperationStatus Status,
    int ProgressPercent,
    string StatusMessage,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    AdminOperationTiming Timing,
    DateTimeOffset? NotBeforeUtc,
    bool DisconnectTargetSessions,
    bool CanCancel,
    bool PointOfNoReturn,
    JsonElement Request,
    string? ResultGameKey = null,
    string? Error = null,
    string? ProtectionArtifactPath = null,
    string? ProtectionArtifactSha256 = null,
    Guid? TargetUniverseId = null);

internal sealed record AdminControlSnapshot(
    int SchemaVersion,
    long EventSequence,
    IReadOnlyDictionary<string, long> Revisions,
    IReadOnlyList<AdminAuditEntry> Activity,
    IReadOnlyList<AdminRuntimeEvent> Events,
    IReadOnlyList<AdminOperationRecord> Operations,
    IReadOnlyList<AdminPendingConfiguration>? PendingConfigurations = null,
    IReadOnlyList<AdminPendingGameAction>? PendingActions = null);

internal sealed record AdminPendingGameAction(
    string GameKey,
    Guid UniverseId,
    string Actor,
    AdministrativeGameAction Action);

internal sealed record AdminPendingConfiguration(
    string Id,
    string GameKey,
    Guid UniverseId,
    string Actor,
    IReadOnlyList<string> ChangedPaths,
    AdminGameSettingsUpdate Update);

internal sealed record AdminMutationRecord(long Revision, AdminRuntimeEvent Event);

internal sealed class AdminControlStore
{
    public const int CurrentSchemaVersion = 1;
    private const int MaximumActivityEntries = 2_000;
    private const int MaximumEventEntries = 2_000;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, long> _revisions;
    private readonly List<AdminAuditEntry> _activity;
    private readonly List<AdminRuntimeEvent> _events;
    private readonly List<AdminOperationRecord> _operations;
    private readonly List<AdminPendingConfiguration> _pendingConfigurations;
    private readonly List<AdminPendingGameAction> _pendingActions;
    private long _eventSequence;
    private AdminControlSnapshot _committed;

    private AdminControlStore(string path, AdminControlSnapshot snapshot)
    {
        Path = path;
        _eventSequence = snapshot.EventSequence;
        _revisions = new Dictionary<string, long>(
            snapshot.Revisions,
            StringComparer.OrdinalIgnoreCase);
        _activity = snapshot.Activity.Select(entry => entry with
        {
            ChangedPaths = Array.AsReadOnly(entry.ChangedPaths.ToArray())
        }).ToList();
        _events = snapshot.Events.OrderBy(item => item.Sequence).ToList();
        _operations = snapshot.Operations.ToList();
        _pendingConfigurations = (snapshot.PendingConfigurations ?? []).ToList();
        _pendingActions = (snapshot.PendingActions ?? []).Select(pending => pending with
        {
            Action = OpenTwGame.CaptureAdministrativeAction(pending.Action)
        }).ToList();
        _committed = CaptureState();
    }

    public string Path { get; }

    public string GameplayStatePath => Path.EndsWith(".admin.json", StringComparison.Ordinal)
        ? Path[..^".admin.json".Length]
        : Path;

    public static AdminControlStore Load(string statePath)
    {
        var path = System.IO.Path.GetFullPath(statePath) + ".admin.json";
        CleanupStaleTemporaryFiles(path);
        if (!File.Exists(path))
        {
            return new AdminControlStore(
                path,
                new AdminControlSnapshot(
                    CurrentSchemaVersion,
                    0,
                    new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase),
                    [],
                    [],
                    []));
        }

        var snapshot = JsonSerializer.Deserialize<AdminControlSnapshot>(
                File.ReadAllText(path),
                JsonOptions)
            ?? throw new InvalidDataException(
                $"OpenTW admin control state '{path}' is empty.");
        if (snapshot.SchemaVersion != CurrentSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported OpenTW admin control schema {snapshot.SchemaVersion}; " +
                $"expected {CurrentSchemaVersion}.");
        }

        return new AdminControlStore(path, snapshot);
    }

    private static void CleanupStaleTemporaryFiles(string path)
    {
        var directory = System.IO.Path.GetDirectoryName(path);
        if (directory is null || !Directory.Exists(directory))
        {
            return;
        }

        var staleBefore = DateTime.UtcNow - TimeSpan.FromHours(1);
        foreach (var temporaryPath in Directory.EnumerateFiles(
                     directory,
                     System.IO.Path.GetFileName(path) + ".*.tmp"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(temporaryPath) < staleBefore)
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (IOException)
            {
                // A live writer or a later startup can retry cleanup.
            }
            catch (UnauthorizedAccessException)
            {
                // The control store remains usable when cleanup is not permitted.
            }
        }
    }

    public long GetRevision(string key)
    {
        return Volatile.Read(ref _committed).Revisions.TryGetValue(key, out var revision) ? revision : 1;
    }

    public IReadOnlyList<AdminAuditEntry> GetActivity(string? key = null, int limit = 200)
    {
        return Volatile.Read(ref _committed).Activity
                .Where(entry => key is null || string.Equals(
                    entry.GameKey,
                    key,
                    StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(entry => entry.OccurredAtUtc)
                .Take(Math.Clamp(limit, 1, 1_000))
                .ToArray();
    }

    public IReadOnlyList<AdminRuntimeEvent> GetEventsAfter(long sequence, int limit = 2_000)
    {
        return Volatile.Read(ref _committed).Events
                .Where(item => item.Sequence > sequence)
                .OrderBy(item => item.Sequence)
                .Take(Math.Clamp(limit, 1, MaximumEventEntries))
                .ToArray();
    }

    public long OldestEventSequence
    {
        get
        {
            var snapshot = Volatile.Read(ref _committed);
            return snapshot.Events.Count == 0 ? snapshot.EventSequence + 1 : snapshot.Events[0].Sequence;
        }
    }

    public IReadOnlyList<AdminOperationRecord> GetOperations(int limit = 200)
    {
        return Volatile.Read(ref _committed).Operations
                .OrderByDescending(operation => operation.CreatedAtUtc)
                .Take(Math.Clamp(limit, 1, 1_000))
                .ToArray();
    }

    public AdminOperationRecord GetOperation(string id)
    {
        return Volatile.Read(ref _committed).Operations.FirstOrDefault(operation => operation.Id == id)
                ?? throw new KeyNotFoundException($"Admin operation '{id}' does not exist.");
    }

    public IReadOnlyList<AdminOperationRecord> GetPendingOperations()
    {
        return Volatile.Read(ref _committed).Operations.Where(operation => operation.Status is not
                    (AdminOperationStatus.Completed or AdminOperationStatus.Failed or AdminOperationStatus.Canceled))
                .OrderBy(operation => operation.CreatedAtUtc)
                .ToArray();
    }

    public bool ContainsOperation(string id) =>
        Volatile.Read(ref _committed).Operations.Any(operation => operation.Id == id);

    public Task InvalidatePendingWorkAfterGameplayRestoreAsync(CancellationToken cancellationToken) =>
        CommitAsync(() =>
        {
            const string reason = "Gameplay state was restored separately. Confirm and submit the change again.";
            foreach (var pending in _pendingConfigurations)
                RecordRestoreInvalidation("configuration.restore-invalidated", pending.GameKey, pending.Id);
            foreach (var pending in _pendingActions)
                RecordRestoreInvalidation("action.restore-invalidated", pending.GameKey, pending.Action.Id.ToString("N"));
            _pendingConfigurations.Clear();
            _pendingActions.Clear();
            for (var i = 0; i < _operations.Count; i++)
            {
                var operation = _operations[i];
                if (operation.Status is AdminOperationStatus.Completed or AdminOperationStatus.Failed or
                    AdminOperationStatus.Canceled) continue;
                _operations[i] = operation with
                {
                    Status = AdminOperationStatus.Failed,
                    StatusMessage = "Invalidated by gameplay restore",
                    UpdatedAtUtc = DateTimeOffset.UtcNow,
                    CanCancel = false,
                    Error = reason
                };
                RecordRestoreInvalidation("operation.restore-invalidated", operation.GameKey, operation.Id);
            }
            return true;

            void RecordRestoreInvalidation(string action, string? key, string id) =>
                AddActivity(new AdminAuditEntry(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow,
                    "server", action, key, key is null ? 0 : GetRevision(key), [], "failed", id, reason));
        }, cancellationToken);

    public Task<AdminMutationRecord> RecordMutationAsync(
        string actor,
        string action,
        string key,
        IReadOnlyList<string> changedPaths,
        string eventType,
        object? eventPayload,
        string? operationId,
        CancellationToken cancellationToken)
    {
        var ownedPaths = Array.AsReadOnly(changedPaths.ToArray());
        var ownedPayload = CaptureEventPayload(eventPayload);
        return CommitAsync(() => RecordMutationCore(actor, action, key, ownedPaths,
            eventType, ownedPayload, operationId), cancellationToken);
    }

    private AdminMutationRecord RecordMutationCore(string actor, string action, string key,
        IReadOnlyList<string> ownedPaths, string eventType, object? eventPayload, string? operationId)
    {
        var revision = GetRevision(key) + 1;
        lock (_revisions)
        {
            _revisions[key] = revision;
        }

        AddActivity(new AdminAuditEntry(
            Guid.NewGuid().ToString("N"),
            DateTimeOffset.UtcNow,
            actor,
            action,
            key,
            revision,
            ownedPaths,
            "succeeded",
            operationId));
        var runtimeEvent = CreateEvent(eventType, key, revision, eventPayload);
        AddEvent(runtimeEvent);
        return new AdminMutationRecord(revision, runtimeEvent);
    }

    public IReadOnlyList<AdminPendingConfiguration> GetPendingConfigurations()
    {
        var pending = Volatile.Read(ref _committed).PendingConfigurations;
        return pending is not { Count: > 0 } ? [] :
            JsonSerializer.Deserialize<AdminPendingConfiguration[]>(
                JsonSerializer.SerializeToUtf8Bytes(pending, JsonOptions), JsonOptions)!;
    }

    public bool HasPendingConfiguration(string key) =>
        Volatile.Read(ref _committed).PendingConfigurations?.Any(
            pending => pending.GameKey.Equals(key, StringComparison.OrdinalIgnoreCase)) == true;

    public bool HasPendingGameMutation(string key) => HasPendingConfiguration(key) ||
        Volatile.Read(ref _committed).PendingActions?.Any(
            pending => pending.GameKey.Equals(key, StringComparison.OrdinalIgnoreCase)) == true;

    public IReadOnlyList<AdminPendingGameAction> GetPendingActions() =>
        Volatile.Read(ref _committed).PendingActions?.ToArray() ?? [];

    public Task<AdminPendingGameAction> BeginActionAsync(AdminPendingGameAction pending, CancellationToken cancellationToken)
    {
        var owned = pending with { Action = OpenTwGame.CaptureAdministrativeAction(pending.Action) };
        return CommitAsync(() =>
        {
            if (_pendingConfigurations.Any(item => item.GameKey.Equals(owned.GameKey, StringComparison.OrdinalIgnoreCase)) ||
                _pendingActions.Any(item => item.GameKey.Equals(owned.GameKey, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Game '{owned.GameKey}' has an administration change awaiting durable recovery.");
            _pendingActions.Add(owned);
            return owned;
        }, cancellationToken);
    }

    public Task<AdminMutationRecord> CompleteActionAsync(AdministrativeGameActionReceipt receipt, CancellationToken cancellationToken) =>
        CommitAsync(() =>
        {
            var pending = _pendingActions.Single(item => item.Action.Id == receipt.Action.Id);
            if (!OpenTwGame.AdministrativeReceiptMatchesRequest(receipt, pending.Action))
                throw new InvalidOperationException("Administration action receipt does not match the prepared request.");
            AdminMutationRecord mutation;
            if (receipt.Action.Kind == AdministrativeGameActionKind.ClearTavernWall)
                mutation = RecordMutationCore(pending.Actor, "tavern.wall.cleared", pending.GameKey,
                    ["tavern.wall"], "tavern.wall.cleared", new { removedPosts = receipt.RemovedPosts }, null);
            else if (receipt.Action.Kind == AdministrativeGameActionKind.PatchLiveRecord)
            {
                var audit = receipt.LiveEdit ?? throw new InvalidOperationException("Live edit receipt has no audit result.");
                mutation = RecordMutationCore(pending.Actor, "live-record.patch", pending.GameKey,
                    receipt.Action.LivePatch!.Changes.Keys.Select(field => $"/live/{audit.Kind}/{audit.Id}/{field}").ToArray(),
                    "game.live-record.changed", new { kind = audit.Kind, id = audit.Id, before = audit.Before, after = audit.After }, null);
            }
            else
                mutation = RecordMutationCore(pending.Actor,
                    receipt.Action.Enabled ? "observer.eligibility.granted" : "observer.eligibility.revoked", pending.GameKey,
                    ["observerEligibility"], "game.observer-eligibility.changed",
                    new { accountName = receipt.Action.AccountName, enabled = receipt.Action.Enabled }, null);
            _pendingActions.Remove(pending);
            return mutation;
        }, cancellationToken);

    public Task AbortActionAsync(Guid id, CancellationToken cancellationToken) => CommitAsync(() =>
    {
        _pendingActions.RemoveAll(item => item.Action.Id == id);
        return true;
    }, cancellationToken);

    public Task<AdminPendingConfiguration> BeginConfigurationAsync(AdminPendingConfiguration pending,
        CancellationToken cancellationToken)
    {
        var owned = JsonSerializer.Deserialize<AdminPendingConfiguration>(
            JsonSerializer.SerializeToUtf8Bytes(pending, JsonOptions), JsonOptions)!;
        owned = owned with { ChangedPaths = Array.AsReadOnly(owned.ChangedPaths.ToArray()) };
        return CommitAsync(() =>
        {
            if (_pendingConfigurations.Any(item => item.GameKey.Equals(owned.GameKey, StringComparison.OrdinalIgnoreCase)) ||
                _pendingActions.Any(item => item.GameKey.Equals(owned.GameKey, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"Game '{owned.GameKey}' has a configuration change awaiting durable recovery.");
            _pendingConfigurations.Add(owned);
            return owned;
        }, cancellationToken);
    }

    public Task<AdminMutationRecord> CompleteConfigurationAsync(string id, IReadOnlyList<string> effects,
        CancellationToken cancellationToken) => CommitAsync(() =>
        {
            var pending = _pendingConfigurations.Single(item => item.Id == id);
            var mutation = RecordMutationCore(pending.Actor, "configuration.patch", pending.GameKey,
                pending.ChangedPaths, "game.configuration.changed", new { effects }, null);
            _pendingConfigurations.Remove(pending);
            return mutation;
        }, cancellationToken);

    public Task AbortConfigurationAsync(string id, CancellationToken cancellationToken) => CommitAsync(() =>
    {
        _pendingConfigurations.RemoveAll(item => item.Id == id);
        return true;
    }, cancellationToken);

    public Task<AdminRuntimeEvent> RecordEventAsync(
        string type,
        string? key,
        long revision,
        object? payload,
        CancellationToken cancellationToken = default)
    {
        var ownedPayload = CaptureEventPayload(payload);
        return CommitAsync(() =>
        {
            var item = CreateEvent(type, key, revision, ownedPayload);
            AddEvent(item);
            return item;
        }, cancellationToken);
    }

    public Task RecordFailureAsync(
        string actor,
        string action,
        string? key,
        string message,
        string? operationId = null,
        CancellationToken cancellationToken = default)
    {
        return CommitAsync(() =>
        {
            AddActivity(new AdminAuditEntry(
                Guid.NewGuid().ToString("N"),
                DateTimeOffset.UtcNow,
                actor,
                action,
                key,
                key is null ? 0 : GetRevision(key),
                [],
                "failed",
                operationId,
                message));
            return true;
        }, cancellationToken);
    }

    public Task<AdminRuntimeEvent> AddOperationAsync(
        AdminOperationRecord operation,
        CancellationToken cancellationToken)
    {
        var owned = operation with { Request = operation.Request.Clone() };
        return CommitAsync(() =>
        {
            lock (_operations)
            {
                if (operation.Kind == AdminOperationKind.Rebang && _operations.Any(current =>
                        current.Kind == AdminOperationKind.Rebang &&
                        string.Equals(current.GameKey, operation.GameKey, StringComparison.OrdinalIgnoreCase) &&
                        current.Status is not (AdminOperationStatus.Completed or
                            AdminOperationStatus.Failed or AdminOperationStatus.Canceled)))
                    throw new InvalidOperationException(
                        $"Game '{operation.GameKey}' already has a queued or running rebang operation.");
                _operations.Add(owned);
            }
            var started = CreateEvent("operation.started", owned.GameKey,
                owned.GameKey is null ? 0 : GetRevision(owned.GameKey), owned);
            AddEvent(started);
            return started;
        }, cancellationToken);
    }

    public Task<AdminOperationRecord> UpdateOperationAsync(
        string id,
        Func<AdminOperationRecord, AdminOperationRecord> update,
        CancellationToken cancellationToken = default)
    {
        return CommitAsync(() =>
        {
            AdminOperationRecord revised;
            lock (_operations)
            {
                var index = _operations.FindIndex(operation => operation.Id == id);
                if (index < 0)
                {
                    throw new KeyNotFoundException($"Admin operation '{id}' does not exist.");
                }
                var current = _operations[index];
                revised = update(current);
                if (current.Status == AdminOperationStatus.Canceled && revised != current)
                    throw new OperationCanceledException($"Admin operation '{id}' was canceled.");
                revised = revised with { Request = revised.Request.Clone() };
                _operations[index] = revised;
            }
            return revised;
        }, cancellationToken);
    }

    public Task<AdminOperationRecord> CancelOperationAsync(string id, string actor,
        DateTimeOffset now, CancellationToken cancellationToken = default) =>
        UpdateOperationAsync(id, operation =>
        {
            if (!operation.CanCancel || operation.PointOfNoReturn || operation.Status is
                AdminOperationStatus.Completed or AdminOperationStatus.Failed or AdminOperationStatus.Canceled)
                throw new InvalidOperationException(
                    $"Operation '{id}' can no longer be canceled because it reached {operation.Status}.");
            return operation with
            {
                Status = AdminOperationStatus.Canceled,
                StatusMessage = "Canceled by " + actor,
                UpdatedAtUtc = now,
                CanCancel = false
            };
        }, cancellationToken);

    public IReadOnlyList<string> ChangedPathsSince(string key, long revision)
    {
        return Volatile.Read(ref _committed).Activity
                .Where(entry =>
                    entry.GameKey?.Equals(key, StringComparison.OrdinalIgnoreCase) == true &&
                    entry.Revision > revision &&
                    entry.Outcome == "succeeded")
                .SelectMany(entry => entry.ChangedPaths)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
    }

    public bool WasOperationSuccessful(string operationId)
    {
        return Volatile.Read(ref _committed).Activity.Any(entry =>
                entry.OperationId == operationId && entry.Outcome == "succeeded");
    }

    public Task SaveAsync(CancellationToken cancellationToken = default) =>
        CommitAsync(() => true, cancellationToken);

    private async Task<T> CommitAsync<T>(Func<T> mutate, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var result = mutate();
            await SaveCoreAsync(cancellationToken);
            return result;
        }
        catch
        {
            var snapshot = Volatile.Read(ref _committed);
            _eventSequence = snapshot.EventSequence;
            lock (_revisions)
            {
                _revisions.Clear();
                foreach (var item in snapshot.Revisions) _revisions.Add(item.Key, item.Value);
            }
            lock (_activity) { _activity.Clear(); _activity.AddRange(snapshot.Activity); }
            lock (_events) { _events.Clear(); _events.AddRange(snapshot.Events); }
            lock (_operations) { _operations.Clear(); _operations.AddRange(snapshot.Operations); }
            _pendingConfigurations.Clear();
            _pendingConfigurations.AddRange(snapshot.PendingConfigurations ?? []);
            _pendingActions.Clear();
            _pendingActions.AddRange(snapshot.PendingActions ?? []);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private AdminRuntimeEvent CreateEvent(
        string type,
        string? key,
        long revision,
        object? payload)
    {
        var sequence = checked(++_eventSequence);
        return new AdminRuntimeEvent(
            sequence.ToString(System.Globalization.CultureInfo.InvariantCulture),
            sequence,
            type,
            key,
            revision,
            DateTimeOffset.UtcNow,
            CaptureEventPayload(payload));
    }

    private static JsonElement CaptureEventPayload(object? payload)
    {
        if (payload is AdminOperationRecord operation)
            payload = AdminOperationPresentation.ForClient(operation);
        return payload is JsonElement element
            ? element.Clone()
            : JsonSerializer.SerializeToElement(payload ?? new { }, JsonOptions);
    }

    private void AddActivity(AdminAuditEntry entry)
    {
        lock (_activity)
        {
            _activity.Add(entry);
            if (_activity.Count > MaximumActivityEntries)
            {
                _activity.RemoveRange(0, _activity.Count - MaximumActivityEntries);
            }
        }
    }

    private void AddEvent(AdminRuntimeEvent item)
    {
        lock (_events)
        {
            _events.Add(item);
            if (_events.Count > MaximumEventEntries)
            {
                _events.RemoveRange(0, _events.Count - MaximumEventEntries);
            }
        }
    }

    private AdminControlSnapshot CaptureState()
    {
        Dictionary<string, long> revisions;
        AdminAuditEntry[] activity;
        AdminRuntimeEvent[] events;
        AdminOperationRecord[] operations;
        lock (_revisions) revisions = new(_revisions, StringComparer.OrdinalIgnoreCase);
        lock (_activity) activity = _activity.ToArray();
        lock (_events) events = _events.ToArray();
        lock (_operations) operations = _operations.ToArray();
        return new AdminControlSnapshot(
            CurrentSchemaVersion,
            _eventSequence,
            revisions,
            activity,
            events,
            operations,
            Array.AsReadOnly(_pendingConfigurations.ToArray()),
            Array.AsReadOnly(_pendingActions.ToArray()));
    }

    private async Task SaveCoreAsync(CancellationToken cancellationToken)
    {
        var snapshot = CaptureState();
        var directory = System.IO.Path.GetDirectoryName(Path)
            ?? throw new InvalidOperationException("Admin control path has no parent directory.");
        Directory.CreateDirectory(directory);
        var temporaryPath = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 64 * 1024,
            Options = FileOptions.Asynchronous | FileOptions.WriteThrough
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            await using (var stream = new FileStream(temporaryPath, options))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, Path, overwrite: true);
            // Readers and the job worker must never observe a proposed write.
            Volatile.Write(ref _committed, snapshot);
        }
        finally
        {
            try { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
