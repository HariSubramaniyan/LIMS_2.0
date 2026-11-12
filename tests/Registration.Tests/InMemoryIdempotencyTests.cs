using Registration.Api;
using Registration.Application;
using Registration.Infrastructure;

namespace Registration.Tests;

public class InMemoryIdempotencyTests
{
    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly RegistrationResponse Response = new(1001, "SP000001", "SV000001", "SB000001", 100m, 100m, 0m, "NotRequested");

    private static (KeyValueIdempotencyStore Store, Clock Clock) Make()
    {
        var clock = new Clock(new DateTimeOffset(2026, 11, 12, 9, 0, 0, TimeSpan.Zero));
        return (new KeyValueIdempotencyStore(new InMemoryIdempotencyKeyValue(clock)), clock);
    }

    [Fact]
    public async Task Same_rules_as_redis_reserve_complete_and_replay()
    {
        var (store, _) = Make();
        Assert.Equal(IdempotencyBeginKind.Started, (await store.BeginAsync(Sample.Context, "k", "h", default)).Kind);
        Assert.Equal(IdempotencyBeginKind.InProgress, (await store.BeginAsync(Sample.Context, "k", "h", default)).Kind);
        Assert.Equal(IdempotencyBeginKind.KeyReuse, (await store.BeginAsync(Sample.Context, "k", "other", default)).Kind);

        await store.CompleteAsync(Sample.Context, "k", Response, default);
        var replay = await store.BeginAsync(Sample.Context, "k", "h", default);
        Assert.Equal(IdempotencyBeginKind.Replay, replay.Kind);
        Assert.Equal(Response, replay.Replay);
    }

    [Fact]
    public async Task Abort_releases_the_key()
    {
        var (store, _) = Make();
        await store.BeginAsync(Sample.Context, "k", "h", default);
        await store.AbortAsync(Sample.Context, "k", default);
        Assert.Equal(IdempotencyBeginKind.Started, (await store.BeginAsync(Sample.Context, "k", "h", default)).Kind);
    }

    [Fact]
    public async Task An_unfinished_reservation_expires_after_the_two_minute_lease()
    {
        var (store, clock) = Make();
        await store.BeginAsync(Sample.Context, "k", "h", default);

        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal(IdempotencyBeginKind.InProgress, (await store.BeginAsync(Sample.Context, "k", "h", default)).Kind);

        clock.Now += TimeSpan.FromMinutes(1.5);
        Assert.Equal(IdempotencyBeginKind.Started, (await store.BeginAsync(Sample.Context, "k", "h", default)).Kind);
    }

    [Fact]
    public async Task A_completed_record_is_kept_for_24_hours_then_forgotten()
    {
        var (store, clock) = Make();
        await store.BeginAsync(Sample.Context, "k", "h", default);
        await store.CompleteAsync(Sample.Context, "k", Response, default);

        clock.Now += TimeSpan.FromHours(23);
        Assert.Equal(IdempotencyBeginKind.Replay, (await store.BeginAsync(Sample.Context, "k", "h", default)).Kind);

        clock.Now += TimeSpan.FromHours(2);
        Assert.Equal(IdempotencyBeginKind.Started, (await store.BeginAsync(Sample.Context, "k", "h", default)).Kind);
    }

    [Fact]
    public async Task Parallel_requests_for_one_key_produce_exactly_one_reservation()
    {
        var (store, _) = Make();
        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ =>
            Task.Run(() => store.BeginAsync(Sample.Context, "k", "h", default))));

        Assert.Equal(1, results.Count(r => r.Kind == IdempotencyBeginKind.Started));
        Assert.Equal(99, results.Count(r => r.Kind == IdempotencyBeginKind.InProgress));
    }

    [Fact]
    public async Task Keys_do_not_leak_between_tenants_or_users()
    {
        var (store, _) = Make();
        await store.BeginAsync(Sample.Context, "k", "h", default);
        Assert.Equal(IdempotencyBeginKind.Started,
            (await store.BeginAsync(new Registration.Domain.TenantContext(8, 3, 11), "k", "h", default)).Kind);
        Assert.Equal(IdempotencyBeginKind.Started,
            (await store.BeginAsync(new Registration.Domain.TenantContext(7, 3, 12), "k", "h", default)).Kind);
    }
}

public class IdempotencyBackendSettingTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Redis")]
    [InlineData("redis")]
    public void Redis_is_the_default_in_every_environment(string? value)
    {
        Assert.Equal(IdempotencyBackend.Redis, IdempotencyBackendSetting.Resolve(value, isDevelopment: false));
        Assert.Equal(IdempotencyBackend.Redis, IdempotencyBackendSetting.Resolve(value, isDevelopment: true));
    }

    [Fact]
    public void In_memory_is_allowed_only_in_development()
    {
        Assert.Equal(IdempotencyBackend.InMemory, IdempotencyBackendSetting.Resolve("InMemory", isDevelopment: true));
        Assert.Throws<InvalidOperationException>(() => IdempotencyBackendSetting.Resolve("InMemory", isDevelopment: false));
    }

    [Fact]
    public void Unknown_values_stop_startup()
    {
        Assert.Throws<InvalidOperationException>(() => IdempotencyBackendSetting.Resolve("Memcached", isDevelopment: true));
    }
}
