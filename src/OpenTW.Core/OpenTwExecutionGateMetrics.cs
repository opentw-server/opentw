namespace OpenTW.Core;

public sealed record OpenTwExecutionGateMetrics(
    long CommandEntries,
    long CommandWaitTicks,
    long MaximumCommandWaitTicks,
    long BackgroundTicksDeferred = 0);
