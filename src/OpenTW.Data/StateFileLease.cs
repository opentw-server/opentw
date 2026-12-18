using System.Text;

namespace OpenTW.Data;

public sealed class StateFileLease : IDisposable
{
    private readonly FileStream _stream;
    private int _disposed;

    private StateFileLease(string statePath, string owner, FileStream stream)
    {
        StatePath = Path.GetFullPath(statePath);
        LockPath = StatePath + ".lock";
        Owner = owner;
        _stream = stream;
    }

    public string StatePath { get; }

    public string LockPath { get; }

    public string Owner { get; }

    public static StateFileLease Acquire(string statePath, string owner)
    {
        if (string.IsNullOrWhiteSpace(statePath))
        {
            throw new ArgumentException("State path cannot be empty.", nameof(statePath));
        }

        if (string.IsNullOrWhiteSpace(owner))
        {
            throw new ArgumentException("Lease owner cannot be empty.", nameof(owner));
        }

        var fullStatePath = Path.GetFullPath(statePath);
        var directory = Path.GetDirectoryName(fullStatePath)
            ?? throw new InvalidOperationException("State path has no parent directory.");
        Directory.CreateDirectory(directory);
        var lockPath = fullStatePath + ".lock";

        FileStream stream;
        try
        {
            stream = new FileStream(
                lockPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
        }
        catch (IOException exception)
        {
            throw new InvalidOperationException(
                $"OpenTW state '{fullStatePath}' is already in use. Stop the server or other admin operation first.",
                exception);
        }

        try
        {
            var metadata = Encoding.UTF8.GetBytes(
                $"owner={owner.Trim()}\npid={Environment.ProcessId}\nacquired={DateTimeOffset.UtcNow:O}\n");
            stream.SetLength(0);
            stream.Write(metadata);
            stream.Flush(flushToDisk: true);
            return new StateFileLease(fullStatePath, owner.Trim(), stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _stream.Dispose();
        }
    }
}
