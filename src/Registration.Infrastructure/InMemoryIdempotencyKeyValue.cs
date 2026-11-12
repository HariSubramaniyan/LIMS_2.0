namespace Registration.Infrastructure;

/// <summary>
/// DEVELOPMENT ONLY key-value backend for the idempotency rules, used when no Redis server is available.
/// Keys live in this process only: they are lost on restart and are not shared between API instances, so it
/// must never be used in production (the API refuses to start with it outside Development). Reservation is
/// atomic within the process and entries expire like Redis keys.
/// </summary>
public sealed class InMemoryIdempotencyKeyValue(TimeProvider time) : IIdempotencyKeyValue
{
    private readonly object gate = new();
    private readonly Dictionary<string, (string Value, DateTimeOffset Expires)> entries = [];

    public Task<bool> TrySetIfAbsentAsync(string key, string value, TimeSpan ttl, CancellationToken ct)
    {
        lock (gate)
        {
            if (Live(key, out _)) return Task.FromResult(false);
            entries[key] = (value, time.GetUtcNow() + ttl);
            return Task.FromResult(true);
        }
    }

    public Task<string?> GetAsync(string key, CancellationToken ct)
    {
        lock (gate)
        {
            return Task.FromResult(Live(key, out var entry) ? entry.Value : null);
        }
    }

    public Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken ct)
    {
        lock (gate)
        {
            entries[key] = (value, time.GetUtcNow() + ttl);
        }
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        lock (gate)
        {
            entries.Remove(key);
        }
        return Task.CompletedTask;
    }

    // Caller holds the gate. Removes the entry when it has expired.
    private bool Live(string key, out (string Value, DateTimeOffset Expires) entry)
    {
        if (entries.TryGetValue(key, out entry))
        {
            if (entry.Expires > time.GetUtcNow()) return true;
            entries.Remove(key);
        }
        return false;
    }
}
