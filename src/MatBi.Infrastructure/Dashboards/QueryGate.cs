using System.Collections.Concurrent;

namespace MatBi.Infrastructure.Dashboards;

/// <summary>Lets only a few queries of one person run at a time, so that a page with many tiles does not keep the database from everybody else. The others wait, unless the browser gives them up.</summary>
public sealed class QueryGate
{
    public const int AtOnce = 4;
    private readonly ConcurrentDictionary<long, SemaphoreSlim> _people = new();

    public async Task<IDisposable> EnterAsync(long person, CancellationToken cancel)
    {
        var gate = _people.GetOrAdd(person, _ => new SemaphoreSlim(AtOnce, AtOnce));
        await gate.WaitAsync(cancel);
        return new Leave(gate);
    }

    private sealed class Leave(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
