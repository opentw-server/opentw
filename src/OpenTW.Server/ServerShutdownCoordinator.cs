namespace OpenTW.Server;

internal sealed record ServerShutdownStatus(
    bool Pending, bool Stopping, bool CanCancel, DateTimeOffset? DeadlineUtc,
    int SecondsRemaining, string Message, bool SignalRequested);

// Allow abort/override during countdown, then give the final notice time to arrive.
internal sealed class ServerShutdownCoordinator(
    Func<string, CancellationToken, Task> broadcast,
    Action stopServer,
    int signalDelaySeconds = 60,
    TimeProvider? timeProvider = null)
{
    private readonly object gate = new();
    private readonly SemaphoreSlim tickGate = new(1, 1);
    private readonly Queue<string> announcements = new();
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private DateTimeOffset? deadline;
    private int nextWarningSeconds;
    private long startedAt;
    private int delaySeconds;
    private long? finalDeliveredAt;
    private string message = "";
    private bool pending;
    private bool stopping;
    private bool signalRequested;
    private bool stopIssued;

    public ServerShutdownStatus Status
    {
        get
        {
            lock (gate)
                return new(pending, stopping, pending && !stopping && !signalRequested,
                    deadline, RemainingSeconds(), message, signalRequested);
        }
    }

    public ServerShutdownStatus Schedule(int delaySeconds, string? notice)
    {
        if (delaySeconds is < 0 or > 300)
            throw new ArgumentException("Shutdown delay must be between 0 and 300 seconds.");
        var text = (notice ?? "").Trim();
        if (text.Length > 1000 || text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw new ArgumentException("Shutdown message must be at most 1000 characters without control codes.");
        lock (gate)
        {
            if (pending) throw new InvalidOperationException("A server shutdown is already pending.");
            Begin(delaySeconds, text);
            return Status;
        }
    }

    public ServerShutdownStatus Abort()
    {
        lock (gate)
        {
            if (!pending || stopping || signalRequested)
                throw new InvalidOperationException("This shutdown cannot be aborted.");
            pending = false;
            deadline = null;
            message = "";
            announcements.Enqueue("\r\n\r\n\aAborting shutdown.\r\n");
            return Status;
        }
    }

    public ServerShutdownStatus Now()
    {
        lock (gate)
        {
            if (!pending || stopping)
                throw new InvalidOperationException("There is no countdown to override.");
            BeginFinalNotice(overridden: true);
            return Status;
        }
    }

    public void RequestSignal()
    {
        lock (gate)
        {
            if (signalRequested || stopping) return;
            signalRequested = true;
            if (!pending) Begin(signalDelaySeconds, "");
            else
            {
                // A service stop must not extend an operator's shorter countdown.
                if (signalDelaySeconds < RemainingSeconds())
                {
                    SetDeadline(signalDelaySeconds);
                    if (signalDelaySeconds == 0) BeginFinalNotice(overridden: true);
                    else QueueWarning();
                }
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await TickAsync(cancellationToken);
                await Task.Delay(TimeSpan.FromMilliseconds(100), clock, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Shutdown coordinator failed: {error}");
            stopServer();
        }
    }

    internal async Task TickAsync(CancellationToken cancellationToken = default)
    {
        await tickGate.WaitAsync(cancellationToken);
        try
        {
            string[] notices;
            lock (gate)
            {
                if (pending && !stopping)
                {
                    if (RemainingSeconds() == 0) BeginFinalNotice(overridden: false);
                    else if (RemainingSeconds() <= nextWarningSeconds) QueueWarning();
                }
                notices = announcements.ToArray();
                announcements.Clear();
            }
            foreach (var notice in notices)
            {
                Console.WriteLine(notice.Trim().Replace("\a", "", StringComparison.Ordinal));
                await broadcast(notice, cancellationToken);
            }
            var stop = false;
            lock (gate)
            {
                if (stopping && announcements.Count == 0)
                {
                    // Start the delivery grace period after writes finish, not before.
                    finalDeliveredAt ??= clock.GetTimestamp();
                    if (!stopIssued && clock.GetElapsedTime(finalDeliveredAt.Value).TotalSeconds >= 2)
                    {
                        stopIssued = true;
                        stop = true;
                    }
                }
            }
            if (stop) stopServer();
        }
        finally { tickGate.Release(); }
    }

    private void Begin(int seconds, string text)
    {
        pending = true;
        message = text;
        SetDeadline(seconds);
        if (message.Length > 0) announcements.Enqueue("\r\n\r\n" + message + "\r\n");
        if (seconds == 0) BeginFinalNotice(overridden: false);
        else QueueWarning();
    }

    private void QueueWarning()
    {
        var seconds = RemainingSeconds();
        var duration = seconds >= 60 && seconds % 60 == 0
            ? seconds == 60 ? "1 minute." : $"{seconds / 60} minutes."
            : seconds == 1 ? "1 second." : $"{seconds} seconds.";
        announcements.Enqueue("\r\n\r\n\aThe server will shut down in " + duration + "\r\n");
        // The five-minute TWGS delay next warns at three, then two and one.
        var nextMinutes = Math.Min(3, (seconds - 1) / 60);
        nextWarningSeconds = nextMinutes * 60;
    }

    private void BeginFinalNotice(bool overridden)
    {
        stopping = true;
        SetDeadline(0);
        announcements.Enqueue(overridden
            ? "\r\n\r\n\aShutdown delay overridden.  The server is shutting down.\r\n"
            : "\r\n\r\n\aThe server is shutting down.\r\n");
    }

    private void SetDeadline(int seconds)
    {
        delaySeconds = seconds;
        startedAt = clock.GetTimestamp();
        deadline = clock.GetUtcNow().AddSeconds(seconds);
    }

    private int RemainingSeconds() => deadline is null ? 0 :
        Math.Max(0, (int)Math.Ceiling(delaySeconds - clock.GetElapsedTime(startedAt).TotalSeconds));
}
