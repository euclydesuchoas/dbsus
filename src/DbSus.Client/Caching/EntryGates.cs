namespace DbSus.Client.Caching;

/// <summary>
/// One gate per key (the folder of a cache entry), so that the calls of one client that want the
/// same entry go one at a time. A gate lives only while a call holds it or waits for it: the last
/// to leave removes it, so a client that lives long does not keep one for every entry it has
/// ever touched.
/// </summary>
internal sealed class EntryGates
{
    private readonly Dictionary<string, Gate> _gates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets how many gates exist now; tests check it.</summary>
    internal int Count
    {
        get
        {
            lock (_gates)
            {
                return _gates.Count;
            }
        }
    }

    /// <summary>
    /// Waits for the gate of <paramref name="key"/> and holds it until the result is disposed. A
    /// wait that is canceled holds nothing and leaves nothing behind.
    /// </summary>
    public async Task<IDisposable> EnterAsync(string key, CancellationToken cancellationToken)
    {
        Gate gate;
        lock (_gates)
        {
            if (!_gates.TryGetValue(key, out var found))
            {
                found = new Gate();
                _gates.Add(key, found);
            }

            found.Users++;
            gate = found;
        }

        try
        {
            await gate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Leave(key, gate);
            throw;
        }

        return new Holder(this, key, gate);
    }

    // A gate that no call holds or waits for is removed and disposed; a later call makes a new one.
    private void Leave(string key, Gate gate)
    {
        lock (_gates)
        {
            if (--gate.Users == 0)
            {
                _gates.Remove(key);
                gate.Semaphore.Dispose();
            }
        }
    }

    private sealed class Gate
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        // The calls that hold the gate or wait for it; guarded by the dictionary's lock.
        public int Users { get; set; }
    }

    private sealed class Holder(EntryGates owner, string key, Gate gate) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            // Released before leaving: leaving may dispose the semaphore, when no one waits.
            gate.Semaphore.Release();
            owner.Leave(key, gate);
        }
    }
}
