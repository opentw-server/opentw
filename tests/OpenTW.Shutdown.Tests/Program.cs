using OpenTW.Server;

var clock = new TestClock();
var messages = new List<string>();
var stops = 0;
var coordinator = new ServerShutdownCoordinator((text, _) =>
{
    messages.Add(text);
    return Task.CompletedTask;
}, () => stops++, timeProvider: clock);
coordinator.Schedule(300, "Installing an update");
await coordinator.TickAsync();
Check(messages.Count == 2 && messages[0].Contains("Installing an update") && messages[1].Contains("5 minutes."));
clock.Advance(60);
await coordinator.TickAsync();
Check(messages.Count == 2);
foreach (var minutes in new[] { 3, 2, 1 })
{
    clock.Advance(60);
    await coordinator.TickAsync();
    Check(messages.Last().Contains(minutes == 1 ? "1 minute." : $"{minutes} minutes."));
}
clock.Advance(60);
await coordinator.TickAsync();
Check(coordinator.Status.Stopping && !coordinator.Status.CanCancel && stops == 0);
Check(messages.Last() == "\r\n\r\n\aThe server is shutting down.\r\n");
clock.Advance(1);
await coordinator.TickAsync();
Check(stops == 0);
clock.Advance(1);
await coordinator.TickAsync();
await coordinator.TickAsync();
Check(stops == 1);
Console.WriteLine("PASS TWGS five/three/two/one minute warnings and final delivery grace");

var aborted = new ServerShutdownCoordinator((text, _) =>
{
    messages.Add(text);
    return Task.CompletedTask;
}, () => stops++, timeProvider: clock);
aborted.Schedule(60, null);
await aborted.TickAsync();
aborted.Abort();
await aborted.TickAsync();
Check(!aborted.Status.Pending && messages.Last().Contains("\aAborting shutdown."));
clock.Advance(600);
await aborted.TickAsync();
Check(stops == 1);
aborted.Schedule(300, "Again");
await aborted.TickAsync();
aborted.Now();
await aborted.TickAsync();
Check(messages.Last().Contains("Shutdown delay overridden.  The server is shutting down."));
clock.Advance(2);
await aborted.TickAsync();
Check(stops == 2);
Console.WriteLine("PASS abort preserves server and shutdown-now overrides countdown");

var signaled = new ServerShutdownCoordinator((text, _) =>
{
    messages.Add(text);
    return Task.CompletedTask;
}, () => stops++, signalDelaySeconds: 60, timeProvider: clock);
signaled.RequestSignal();
var deadline = signaled.Status.DeadlineUtc;
signaled.RequestSignal();
Check(signaled.Status.SignalRequested && !signaled.Status.CanCancel && signaled.Status.DeadlineUtc == deadline);
try { signaled.Abort(); throw new Exception("Service stop was abortable"); }
catch (InvalidOperationException) { }
await signaled.TickAsync();
clock.Advance(60);
await signaled.TickAsync();
clock.Advance(2);
await signaled.TickAsync();
Check(stops == 3);
Console.WriteLine("PASS service signal requests are irreversible and do not reset timer");

var stableTimer = new ServerShutdownCoordinator((_, _) => Task.CompletedTask, () => stops++, timeProvider: clock);
stableTimer.Schedule(60, "");
clock.ShiftWallClock(3600);
await stableTimer.TickAsync();
Check(stableTimer.Status.SecondsRemaining == 60 && !stableTimer.Status.Stopping);
clock.Advance(60);
clock.ShiftWallClock(-7200);
await stableTimer.TickAsync();
Check(stableTimer.Status.Stopping);
clock.Advance(2);
await stableTimer.TickAsync();
Check(stops == 4);
Console.WriteLine("PASS countdown uses elapsed time independent of wall-clock changes");

foreach (var delay in new[] { -1, 301 })
{
    try { new ServerShutdownCoordinator((_, _) => Task.CompletedTask, () => { }).Schedule(delay, ""); throw new Exception("Invalid delay accepted"); }
    catch (ArgumentException) { }
}
try { new ServerShutdownCoordinator((_, _) => Task.CompletedTask, () => { }).Schedule(1, "\u001b[2J"); throw new Exception("Control injection accepted"); }
catch (ArgumentException) { }
Console.WriteLine("PASS invalid delays and terminal control injection rejected");

static void Check(bool value)
{
    if (!value) throw new Exception("Shutdown assertion failed");
}

sealed class TestClock : TimeProvider
{
    private DateTimeOffset now = DateTimeOffset.UnixEpoch;
    private long elapsedTicks;
    public override DateTimeOffset GetUtcNow() => now;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => elapsedTicks;
    public void Advance(int seconds)
    {
        now = now.AddSeconds(seconds);
        elapsedTicks += seconds * TimeSpan.TicksPerSecond;
    }
    public void ShiftWallClock(int seconds) => now = now.AddSeconds(seconds);
}
