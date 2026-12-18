using System.Collections.Concurrent;

namespace OpenTW.Server;

internal sealed class ActiveClientRegistry(Action<Exception>? onUnhandledException = null)
{
    private readonly ConcurrentDictionary<long, Task> _tasks = new();
    private long _nextClientId;

    public int Count => _tasks.Count;

    public void Start(Func<Task> clientHandler)
    {
        ArgumentNullException.ThrowIfNull(clientHandler);
        var clientId = Interlocked.Increment(ref _nextClientId);
        var task = Task.Run(async () =>
        {
            try
            {
                await clientHandler();
            }
            catch (Exception exception)
            {
                onUnhandledException?.Invoke(exception);
            }
        });

        if (!_tasks.TryAdd(clientId, task))
        {
            throw new InvalidOperationException($"Unable to register client task {clientId}.");
        }

        _ = task.ContinueWith(
            (completedTask, state) =>
            {
                _ = completedTask.Exception;
                var (registry, id) = ((ActiveClientRegistry Registry, long Id))state!;
                registry._tasks.TryRemove(id, out _);
            },
            (Registry: this, Id: clientId),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public async Task DrainAsync()
    {
        var tasks = _tasks.Values.ToArray();
        if (tasks.Length > 0)
        {
            await Task.WhenAll(tasks);
        }
    }
}
