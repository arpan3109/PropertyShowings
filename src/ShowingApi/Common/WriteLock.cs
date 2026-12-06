namespace ShowingApi.Common;

/// <summary>
/// Serialises write handlers inside this process. SQLite allows a single writer, so this avoids
/// "database is locked" under bursts. It is NOT what guarantees correctness: the conditional UPDATE
/// and the DB constraints do, so correctness also holds with several instances on a server database.
/// </summary>
public sealed class WriteLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<IDisposable> AcquireAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        return new Releaser(_gate);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }
}
