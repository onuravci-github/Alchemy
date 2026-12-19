namespace Alchemy;

/// <summary>
/// Weighted memory gate: each job reserves its estimated MB and waits for room if the total would exceed the cap.
/// This keeps many large images from being opened at once and bloating RAM, while small jobs still run in parallel.
/// </summary>
public sealed class MemoryGate(long capacityMb)
{
    readonly long _cap = Math.Max(64, capacityMb);
    readonly object _lock = new();
    long _used;

    public long UsedMb { get { lock (_lock) return _used; } }

    public async Task<IDisposable> EnterAsync(long mb, CancellationToken ct)
    {
        mb = Math.Clamp(mb, 1, _cap);   // a job larger than the cap can still run (alone)
        while (true)
        {
            lock (_lock)
                if (_used + mb <= _cap) { _used += mb; return new Lease(this, mb); }
            await Task.Delay(40, ct);
        }
    }

    sealed class Lease(MemoryGate g, long mb) : IDisposable
    {
        bool _done;
        public void Dispose() { if (_done) return; _done = true; lock (g._lock) g._used -= mb; }
    }
}
