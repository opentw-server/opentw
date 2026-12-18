namespace OpenTW.Server;

internal sealed record GameExecutionGateHealthSnapshot(
    string Key,
    string Name,
    long CommandEntries,
    double CommandWaitSeconds,
    double MaximumCommandWaitSeconds);

internal sealed record ServerHealthSnapshot(
    string Status,
    long UptimeSeconds,
    int ActiveSessions,
    int MaximumSessions,
    long AcceptedSessions,
    long RejectedSessions,
    long CommandsProcessed,
    long ClientFaults,
    long ActorFaults,
    long SaveFailures,
    long SavesCompleted,
    double SaveDurationSeconds,
    double LastSaveDurationSeconds,
    double MaximumSaveDurationSeconds,
    int Games,
    int OnlinePlayers,
    long ManagedMemoryBytes,
    long WorkingSetBytes,
    IReadOnlyList<GameExecutionGateHealthSnapshot> ExecutionGates);

internal sealed class ServerRuntimeMetrics
{
    private readonly DateTimeOffset _startedAtUtc = DateTimeOffset.UtcNow;
    private long _acceptedSessions;
    private long _rejectedSessions;
    private long _commandsProcessed;
    private long _clientFaults;
    private long _actorFaults;
    private long _saveFailures;
    private long _savesCompleted;
    private long _saveDurationTicks;
    private long _lastSaveDurationTicks;
    private long _maximumSaveDurationTicks;

    public void RecordAcceptedSession()
    {
        Interlocked.Increment(ref _acceptedSessions);
    }

    public void RecordRejectedSession()
    {
        Interlocked.Increment(ref _rejectedSessions);
    }

    public void RecordCommand()
    {
        Interlocked.Increment(ref _commandsProcessed);
    }

    public void RecordClientFault()
    {
        Interlocked.Increment(ref _clientFaults);
    }

    public void RecordActorFault()
    {
        Interlocked.Increment(ref _actorFaults);
    }

    public void RecordSaveFailure()
    {
        Interlocked.Increment(ref _saveFailures);
    }

    public void RecordSave(TimeSpan duration)
    {
        var ticks = Math.Max(0, duration.Ticks);
        Interlocked.Increment(ref _savesCompleted);
        Interlocked.Add(ref _saveDurationTicks, ticks);
        Interlocked.Exchange(ref _lastSaveDurationTicks, ticks);
        UpdateMaximum(ref _maximumSaveDurationTicks, ticks);
    }

    public ServerHealthSnapshot Capture(
        int activeSessions,
        int maximumSessions,
        IReadOnlyDictionary<string, OpenTW.Core.OpenTwGame> games)
    {
        var saveFailures = Interlocked.Read(ref _saveFailures);
        var actorFaults = Interlocked.Read(ref _actorFaults);
        var executionGates = games.Values
            .OrderBy(game => game.Key, StringComparer.OrdinalIgnoreCase)
            .Select(game =>
            {
                var metrics = game.CaptureExecutionGateMetrics();
                return new GameExecutionGateHealthSnapshot(
                    game.Key,
                    game.Name,
                    metrics.CommandEntries,
                    TimeSpan.FromTicks(metrics.CommandWaitTicks).TotalSeconds,
                    TimeSpan.FromTicks(
                        metrics.MaximumCommandWaitTicks).TotalSeconds);
            })
            .ToArray();
        return new ServerHealthSnapshot(
            saveFailures == 0 && actorFaults == 0 ? "ok" : "degraded",
            Math.Max(0, (long)(DateTimeOffset.UtcNow - _startedAtUtc).TotalSeconds),
            activeSessions,
            maximumSessions,
            Interlocked.Read(ref _acceptedSessions),
            Interlocked.Read(ref _rejectedSessions),
            Interlocked.Read(ref _commandsProcessed),
            Interlocked.Read(ref _clientFaults),
            actorFaults,
            saveFailures,
            Interlocked.Read(ref _savesCompleted),
            TimeSpan.FromTicks(
                Interlocked.Read(ref _saveDurationTicks)).TotalSeconds,
            TimeSpan.FromTicks(
                Interlocked.Read(ref _lastSaveDurationTicks)).TotalSeconds,
            TimeSpan.FromTicks(
                Interlocked.Read(ref _maximumSaveDurationTicks)).TotalSeconds,
            games.Count,
            games.Values.Sum(game => game.OnlineCount),
            GC.GetTotalMemory(forceFullCollection: false),
            Environment.WorkingSet,
            executionGates);
    }

    private static void UpdateMaximum(ref long target, long value)
    {
        var current = Interlocked.Read(ref target);
        while (value > current)
        {
            var observed = Interlocked.CompareExchange(
                ref target,
                value,
                current);
            if (observed == current)
            {
                break;
            }
            current = observed;
        }
    }
}
