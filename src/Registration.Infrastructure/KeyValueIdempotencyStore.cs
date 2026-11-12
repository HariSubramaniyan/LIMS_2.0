using System.Text.Json;
using Registration.Application;
using Registration.Domain;
using StackExchange.Redis;

namespace Registration.Infrastructure;

/// <summary>The few key-value operations the idempotency store needs, so its rules can be tested without a server.</summary>
public interface IIdempotencyKeyValue
{
    /// <summary>Sets the key only when it does not exist. Returns false when it already existed.</summary>
    Task<bool> TrySetIfAbsentAsync(string key, string value, TimeSpan ttl, CancellationToken ct);

    Task<string?> GetAsync(string key, CancellationToken ct);
    Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

/// <summary>
/// Redis implementation. StackExchange.Redis ignores cancellation tokens, so they are applied with WaitAsync.
/// UNVERIFIED against a running Redis server (none is available in this environment).
/// </summary>
public sealed class RedisIdempotencyKeyValue(IConnectionMultiplexer redis) : IIdempotencyKeyValue
{
    private IDatabase Db => redis.GetDatabase();

    public async Task<bool> TrySetIfAbsentAsync(string key, string value, TimeSpan ttl, CancellationToken ct) =>
        await Db.StringSetAsync(key, value, ttl, When.NotExists).WaitAsync(ct);

    public async Task<string?> GetAsync(string key, CancellationToken ct)
    {
        var value = await Db.StringGetAsync(key).WaitAsync(ct);
        return value.IsNull ? null : value.ToString();
    }

    public async Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken ct) =>
        await Db.StringSetAsync(key, value, ttl).WaitAsync(ct);

    public async Task DeleteAsync(string key, CancellationToken ct) =>
        await Db.KeyDeleteAsync(key).WaitAsync(ct);
}

/// <summary>
/// Idempotency rules (docs/decisions.md #20), independent of the backend (Redis, or the development in-memory store): key idem:{tenantNo}:{userNo}:{key};
/// reserve with set-if-absent and a short in-progress lease; keep the response for 24 hours after success;
/// delete on failure. Any Redis failure is thrown to the caller, which fails closed. Complete and Abort do
/// not check ownership: if a lease expires while the first request is still running, a second request can
/// reserve the same key (accepted limitation, docs/redis-plan.md).
/// </summary>
public sealed class KeyValueIdempotencyStore(IIdempotencyKeyValue store) : IIdempotencyStore
{
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private sealed record Entry(string State, string Hash, RegistrationResponse? Response);

    private const string InProgress = "in-progress";
    private const string Done = "done";

    public async Task<IdempotencyBegin> BeginAsync(TenantContext context, string key, string requestHash, CancellationToken ct)
    {
        var redisKey = KeyFor(context, key);
        var reserved = Serialize(new Entry(InProgress, requestHash, null));
        if (await store.TrySetIfAbsentAsync(redisKey, reserved, Lease, ct))
            return new IdempotencyBegin(IdempotencyBeginKind.Started);

        var existingJson = await store.GetAsync(redisKey, ct);
        if (existingJson is null)
        {
            // The key expired between the two calls; try to reserve it once more.
            return await store.TrySetIfAbsentAsync(redisKey, reserved, Lease, ct)
                ? new IdempotencyBegin(IdempotencyBeginKind.Started)
                : new IdempotencyBegin(IdempotencyBeginKind.InProgress);
        }

        var existing = JsonSerializer.Deserialize<Entry>(existingJson)
            ?? throw new InvalidOperationException("Unreadable idempotency record.");
        if (!string.Equals(existing.Hash, requestHash, StringComparison.Ordinal))
            return new IdempotencyBegin(IdempotencyBeginKind.KeyReuse);
        return existing.State == Done && existing.Response is not null
            ? new IdempotencyBegin(IdempotencyBeginKind.Replay, existing.Response)
            : new IdempotencyBegin(IdempotencyBeginKind.InProgress);
    }

    public async Task CompleteAsync(TenantContext context, string key, RegistrationResponse response, CancellationToken ct)
    {
        var redisKey = KeyFor(context, key);
        var existingJson = await store.GetAsync(redisKey, ct);
        var hash = existingJson is null
            ? throw new InvalidOperationException("Idempotency reservation is gone.")
            : JsonSerializer.Deserialize<Entry>(existingJson)?.Hash ?? throw new InvalidOperationException("Unreadable idempotency record.");
        await store.SetAsync(redisKey, Serialize(new Entry(Done, hash, response)), Retention, ct);
    }

    public Task AbortAsync(TenantContext context, string key, CancellationToken ct) =>
        store.DeleteAsync(KeyFor(context, key), ct);

    // Keys carry numbers and the client's key only: no patient data.
    internal static string KeyFor(TenantContext context, string key) =>
        $"idem:{context.TenantNo}:{context.UserNo}:{key}";

    private static string Serialize(Entry entry) => JsonSerializer.Serialize(entry);
}
