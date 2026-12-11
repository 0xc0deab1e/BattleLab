using BattleLab.Runtime;

namespace BattleLab.Server;

internal sealed record SessionInfo(Guid Id, int IdleTimeoutSeconds);

internal sealed class SessionStore(TimeProvider clock) : BackgroundService
{
    private const int Capacity = 16;
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(15);
    private readonly Dictionary<Guid, Entry> sessions = [];
    private readonly object sync = new();

    public SessionInfo? Create()
    {
        lock (sync)
        {
            Prune();
            if (sessions.Count >= Capacity) return null;
            var id = Guid.NewGuid();
            sessions.Add(id, new Entry(clock.GetUtcNow()));
            return new(id, (int)Timeout.TotalSeconds);
        }
    }

    public (Lease? Lease, int Error) Acquire(Guid id)
    {
        lock (sync)
        {
            Prune();
            if (!sessions.TryGetValue(id, out var entry)) return (null, 404);
            if (entry.Busy) return (null, 409);
            entry.Busy = true;
            return (new Lease(entry.Runtime, () =>
            {
                lock (sync)
                {
                    entry.LastUsed = clock.GetUtcNow();
                    entry.Busy = false;
                }
            }), 0);
        }
    }

    public int Delete(Guid id)
    {
        lock (sync)
        {
            Prune();
            if (!sessions.TryGetValue(id, out var entry)) return 404;
            if (entry.Busy) return 409;
            sessions.Remove(id);
            return 204;
        }
    }

    private void Prune()
    {
        var cutoff = clock.GetUtcNow() - Timeout;
        foreach (var id in sessions.Where(pair => !pair.Value.Busy && pair.Value.LastUsed <= cutoff)
                     .Select(pair => pair.Key).ToArray())
            sessions.Remove(id);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            lock (sync) Prune();
    }

    private sealed class Entry(DateTimeOffset lastUsed)
    {
        public RuntimeSession Runtime { get; } = new();
        public DateTimeOffset LastUsed { get; set; } = lastUsed;
        public bool Busy { get; set; }
    }

    internal sealed class Lease(RuntimeSession runtime, Action release) : IDisposable
    {
        private Action? dispose = release;
        public RuntimeSession Runtime { get; } = runtime;
        public void Dispose() => Interlocked.Exchange(ref dispose, null)?.Invoke();
    }
}
