namespace OpenTW.Server;

internal sealed class RuntimeSessionGate
{
    private readonly object _sync = new();
    private int _activeSessions;
    private bool _maintenanceActive;

    public bool TryEnterSession(out IDisposable? lease)
    {
        lock (_sync)
        {
            if (_maintenanceActive)
            {
                lease = null;
                return false;
            }

            _activeSessions++;
            lease = new Lease(this, maintenance: false);
            return true;
        }
    }

    public IDisposable BeginMaintenance()
    {
        lock (_sync)
        {
            if (_maintenanceActive)
            {
                throw new InvalidOperationException(
                    "Another game administration operation is already in progress.");
            }

            if (_activeSessions > 0)
            {
                throw new InvalidOperationException(
                    "Game administration changes require all gameplay sessions to disconnect.");
            }

            _maintenanceActive = true;
            return new Lease(this, maintenance: true);
        }
    }

    private void Exit(bool maintenance)
    {
        lock (_sync)
        {
            if (maintenance)
            {
                _maintenanceActive = false;
            }
            else
            {
                _activeSessions--;
            }
        }
    }

    private sealed class Lease(RuntimeSessionGate owner, bool maintenance) : IDisposable
    {
        private RuntimeSessionGate? _owner = owner;

        public void Dispose()
        {
            Interlocked.Exchange(ref _owner, null)?.Exit(maintenance);
        }
    }
}
