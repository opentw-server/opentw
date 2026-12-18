using System.Text.Json;
using System.Reflection;
using OpenTW.Core;
using OpenTW.Server;

internal static class AdminControlPersistenceTests
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "opentw-control-commit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await UncommittedChangesStayInvisible(root);
            await FailedEnqueueDoesNotPublishOrLeak(root);
            await FailedAndCanceledUpdatesKeepCommittedStatus(root);
            await FailedSerializationDoesNotLeakAuditState(root);
            await CallerOwnedDataCannotChangeCommittedRecords(root);
            await QueuedEventsOwnTheirSubmittedPayload(root);
            await PrivateOperationRequestsStayPrivate(root);
            await GameplayRestoreInvalidatesPendingWork(root);
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task GameplayRestoreInvalidatesPendingWork(string root)
    {
        var path = Path.Combine(root, "gameplay-only-restore.json");
        var store = AdminControlStore.Load(path);
        var universe = Guid.NewGuid();
        await store.BeginConfigurationAsync(new("stale-config", "A", universe, "review", ["name"],
            new("Newer configuration", null, GameplayRuleSettings.Default)), CancellationToken.None);
        await store.AddOperationAsync(Operation("finished-job") with { Status = AdminOperationStatus.Completed },
            CancellationToken.None);
        await store.AddOperationAsync(Operation("stale-job") with { TargetUniverseId = universe },
            CancellationToken.None);
        await store.InvalidatePendingWorkAfterGameplayRestoreAsync(CancellationToken.None);

        var reopened = AdminControlStore.Load(path);
        await reopened.InvalidatePendingWorkAfterGameplayRestoreAsync(CancellationToken.None);
        Check(reopened.GetPendingConfigurations().Count == 0 && reopened.GetPendingOperations().Count == 0 &&
            reopened.GetOperation("stale-job").Status == AdminOperationStatus.Failed &&
            reopened.GetOperation("finished-job").Status == AdminOperationStatus.Completed &&
            reopened.GetActivity().Count(entry => entry.Action.EndsWith(".restore-invalidated")) == 2,
            "gameplay-only restore discards newer same-universe work durably without rewriting completed jobs");
    }

    private static async Task UncommittedChangesStayInvisible(string root)
    {
        var statePath = Path.Combine(root, "visibility.json");
        var store = AdminControlStore.Load(statePath);
        var activityGate = typeof(AdminControlStore).GetField("_activity", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(store)!;
        var stagedRevisions = (Dictionary<string, long>)typeof(AdminControlStore).GetField("_revisions", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(store)!;
        Monitor.Enter(activityGate);
        var mutation = Task.Run(() => store.RecordMutationAsync("review", "change", "A", ["name"],
            "changed", new { }, null, CancellationToken.None));
        try
        {
            if (!SpinWait.SpinUntil(() =>
                {
                    lock (stagedRevisions) return stagedRevisions.TryGetValue("A", out var revision) && revision == 2;
                }, TimeSpan.FromSeconds(5))) throw new TimeoutException();
            Check(store.GetRevision("A") == 1 && store.GetActivity().Count == 0 &&
                store.GetEventsAfter(0).Count == 0 && store.OldestEventSequence == 1,
                "administration readers see only committed revisions, audit entries, and events");
        }
        finally { Monitor.Exit(activityGate); }
        await mutation;
        var restored = AdminControlStore.Load(statePath);
        Check(store.GetRevision("A") == 2 && restored.GetRevision("A") == 2 &&
            store.GetEventsAfter(0).Single().Sequence == restored.GetEventsAfter(0).Single().Sequence,
            "successful administration commit publishes the same state that reload reads");
    }

    private static async Task FailedEnqueueDoesNotPublishOrLeak(string root)
    {
        var statePath = Path.Combine(root, "enqueue.json");
        var store = AdminControlStore.Load(statePath);
        Directory.CreateDirectory(store.Path);
        try
        {
            await store.AddOperationAsync(Operation("unwritten"), CancellationToken.None);
            throw new Exception("Expected control-state write failure.");
        }
        catch (IOException) { }
        Check(store.GetPendingOperations().Count == 0 && store.GetOperations().Count == 0,
            "failed operation enqueue never becomes executable in memory");
        Directory.Delete(store.Path);
        var item = await store.RecordEventAsync("storage.recovered", null, 0, new { });
        var restored = AdminControlStore.Load(statePath);
        Check(restored.GetPendingOperations().Count == 0 && item.Sequence == 1 &&
            restored.GetEventsAfter(0).Count == 1,
            "a later successful write cannot persist a previously failed enqueue");
    }

    private static async Task FailedAndCanceledUpdatesKeepCommittedStatus(string root)
    {
        var statePath = Path.Combine(root, "update.json");
        var store = AdminControlStore.Load(statePath);
        await store.AddOperationAsync(Operation("pending"), CancellationToken.None);
        File.Delete(store.Path);
        Directory.CreateDirectory(store.Path);
        try
        {
            await store.CancelOperationAsync("pending", "review", DateTimeOffset.UtcNow);
            throw new Exception("Expected cancellation persistence failure.");
        }
        catch (IOException) { }
        Check(store.GetOperation("pending").Status == AdminOperationStatus.Queued &&
            store.GetOperation("pending").CanCancel,
            "failed cancellation does not falsely cancel a committed operation");
        Directory.Delete(store.Path);
        using var cancellation = new CancellationTokenSource();
        try
        {
            await store.UpdateOperationAsync("pending", current =>
            {
                cancellation.Cancel();
                return current with { Status = AdminOperationStatus.Generating, PointOfNoReturn = true };
            }, cancellation.Token);
            throw new Exception("Expected canceled control-state write.");
        }
        catch (OperationCanceledException) { }
        Check(store.GetOperation("pending").Status == AdminOperationStatus.Queued &&
            !store.GetOperation("pending").PointOfNoReturn,
            "canceled persistence does not expose a destructive point of no return");
        await store.UpdateOperationAsync("pending", current => current with { Status = AdminOperationStatus.WaitingForSessions });
        Check(AdminControlStore.Load(statePath).GetOperation("pending").Status == AdminOperationStatus.WaitingForSessions,
            "storage recovery can update the last committed operation normally");
    }

    private static async Task FailedSerializationDoesNotLeakAuditState(string root)
    {
        var statePath = Path.Combine(root, "serialization.json");
        var store = AdminControlStore.Load(statePath);
        try
        {
            await store.RecordMutationAsync("review", "change", "A", ["name"], "changed",
                new ThrowingPayload(), "uncommitted-change", CancellationToken.None);
            throw new Exception("Expected payload serialization failure.");
        }
        catch (InvalidOperationException error) when (error.Message == "payload unavailable") { }
        Check(store.GetRevision("A") == 1 && store.GetActivity().Count == 0 &&
            !store.WasOperationSuccessful("uncommitted-change") && store.OldestEventSequence == 1,
            "failed payload serialization rolls back revision, audit, and sequence changes");
        var item = await store.RecordEventAsync("recovered", "A", 1, new { });
        Check(item.Sequence == 1 && AdminControlStore.Load(statePath).GetActivity().Count == 0,
            "failed audit mutations cannot leak into the next durable event");
    }

    private static async Task CallerOwnedDataCannotChangeCommittedRecords(string root)
    {
        var store = AdminControlStore.Load(Path.Combine(root, "ownership.json"));
        var paths = new[] { "name" };
        await store.RecordMutationAsync("review", "change", "A", paths, "changed", null, null, CancellationToken.None);
        paths[0] = "not-the-change";
        Check(store.GetActivity().Single().ChangedPaths.Single() == "name",
            "committed audit paths do not retain caller-owned mutable arrays");
        using (var document = JsonDocument.Parse("{\"message\":\"owned request\"}"))
            await store.AddOperationAsync(Operation("owned") with { Request = document.RootElement }, CancellationToken.None);
        Check(store.GetOperation("owned").Request.GetProperty("message").GetString() == "owned request",
            "committed operation requests survive disposal of caller JSON documents");
        Check(store.GetEventsAfter(0).Any(item => item.Type == "operation.started" &&
            item.Payload.GetProperty("id").GetString() == "owned"),
            "operation admission and its started event commit together");
    }

    private static async Task QueuedEventsOwnTheirSubmittedPayload(string root)
    {
        foreach (var mutation in new[] { false, true })
            foreach (var disposeDocument in new[] { false, true })
            {
                var path = Path.Combine(root, $"queued-{mutation}-{disposeDocument}.json");
                var store = AdminControlStore.Load(path);
                var gate = (SemaphoreSlim)typeof(AdminControlStore).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(store)!;
                using var document = JsonDocument.Parse("{\"message\":\"original\"}");
                var dictionary = new Dictionary<string, string> { ["message"] = "original" };
                object payload = disposeDocument ? document.RootElement : dictionary;
                await gate.WaitAsync();
                Task write;
                try
                {
                    write = mutation
                        ? store.RecordMutationAsync("review", "change", "A", ["name"], "owned", payload, null, CancellationToken.None)
                        : store.RecordEventAsync("owned", "A", 1, payload);
                    document.Dispose();
                    dictionary["message"] = "modified";
                }
                finally { gate.Release(); }
                await write;
                Check(store.GetEventsAfter(0).Single().Payload.GetProperty("message").GetString() == "original" &&
                    AdminControlStore.Load(path).GetEventsAfter(0).Single().Payload.GetProperty("message").GetString() == "original",
                    $"queued {(mutation ? "mutation" : "event")} owns {(disposeDocument ? "JSON document" : "mutable payload")} before waiting for storage admission");
            }
    }

    private static async Task PrivateOperationRequestsStayPrivate(string root)
    {
        const string secret = "private-operation-password";
        var path = Path.Combine(root, "private-request.json");
        var store = AdminControlStore.Load(path);
        var operation = Operation("private") with
        {
            Request = JsonSerializer.SerializeToElement(new { configuration = new { undergroundPassword = secret } })
        };
        await store.AddOperationAsync(operation, CancellationToken.None);
        Check(!JsonSerializer.Serialize(AdminOperationPresentation.ForClient(operation)).Contains(secret, StringComparison.Ordinal),
            "public operation responses omit their private recovery request");
        Check(!JsonSerializer.Serialize(store.GetEventsAfter(0)).Contains(secret, StringComparison.Ordinal),
            "new operation events do not retain private request secrets");
        var legacy = new AdminRuntimeEvent("1", 1, "operation.progress", "A", 1, DateTimeOffset.UtcNow,
            JsonSerializer.SerializeToElement(operation));
        Check(!JsonSerializer.Serialize(AdminOperationPresentation.ForClient(legacy)).Contains(secret, StringComparison.Ordinal),
            "legacy persisted operation events are redacted before client replay");
        Check(AdminControlStore.Load(path).GetOperation("private").Request.GetProperty("configuration")
            .GetProperty("undergroundPassword").GetString() == secret,
            "redaction preserves the private persisted request needed to recover an operation");
    }

    private static AdminOperationRecord Operation(string id) => new(id, AdminOperationKind.Rebang, "A", "review",
        AdminOperationStatus.Queued, 0, "queued", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
        AdminOperationTiming.Now, null, false, true, false, JsonSerializer.SerializeToElement(new { }));

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    private sealed class ThrowingPayload
    {
        public string Value => throw new InvalidOperationException("payload unavailable");
    }
}
