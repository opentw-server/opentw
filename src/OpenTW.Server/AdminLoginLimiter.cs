using System.Threading.RateLimiting;

namespace OpenTW.Server;

internal sealed class AdminLoginLimiter : IDisposable
{
    private readonly ConcurrencyLimiter concurrent;
    private readonly FixedWindowRateLimiter attempts;

    public AdminLoginLimiter(int concurrency = 2, int attemptsPerMinute = 30)
    {
        concurrent = new(new ConcurrencyLimiterOptions { PermitLimit = concurrency, QueueLimit = 0 });
        attempts = new(new FixedWindowRateLimiterOptions
        {
            PermitLimit = attemptsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            AutoReplenishment = true,
            QueueLimit = 0
        });
    }

    public bool TryEnter(out IDisposable? lease, out int retrySeconds)
    {
        lease = null;
        retrySeconds = 1;
        var slot = concurrent.AttemptAcquire();
        if (!slot.IsAcquired) { slot.Dispose(); return false; }
        using var attempt = attempts.AttemptAcquire();
        if (!attempt.IsAcquired)
        {
            slot.Dispose();
            retrySeconds = attempt.TryGetMetadata(MetadataName.RetryAfter, out var retry)
                ? Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds)) : 60;
            return false;
        }
        lease = slot;
        return true;
    }

    public void Dispose()
    {
        concurrent.Dispose();
        attempts.Dispose();
    }
}
