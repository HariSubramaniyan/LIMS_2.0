using System.Text.Json;
using Registration.Application;
using Registration.Domain;
using Registration.Infrastructure;

namespace Registration.Tests;

// Synthetic data only. The fake key-value client records values and time-to-live; it stands in for Redis
// (none is available here), so these tests cover the store's rules, not Redis itself.

internal sealed class FakeKeyValue : IIdempotencyKeyValue
{
    public Dictionary<string, (string Value, TimeSpan Ttl)> Data { get; } = [];
    public bool Fail { get; set; }

    public Task<bool> TrySetIfAbsentAsync(string key, string value, TimeSpan ttl, CancellationToken ct)
    {
        ThrowIfFailing();
        if (Data.ContainsKey(key)) return Task.FromResult(false);
        Data[key] = (value, ttl);
        return Task.FromResult(true);
    }

    public Task<string?> GetAsync(string key, CancellationToken ct)
    {
        ThrowIfFailing();
        return Task.FromResult(Data.TryGetValue(key, out var v) ? v.Value : null);
    }

    public Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken ct)
    {
        ThrowIfFailing();
        Data[key] = (value, ttl);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string key, CancellationToken ct)
    {
        ThrowIfFailing();
        Data.Remove(key);
        return Task.CompletedTask;
    }

    private void ThrowIfFailing()
    {
        if (Fail) throw new InvalidOperationException("synthetic redis outage");
    }
}

public class KeyValueIdempotencyStoreTests
{
    private static readonly RegistrationResponse Response = new(1001, "SP000001", "SV000001", "SB000001", 100m, 100m, 0m, "NotRequested");

    private static (KeyValueIdempotencyStore Store, FakeKeyValue Kv) Make()
    {
        var kv = new FakeKeyValue();
        return (new KeyValueIdempotencyStore(kv), kv);
    }

    [Fact]
    public async Task First_request_reserves_the_key_with_the_short_lease()
    {
        var (store, kv) = Make();
        var begin = await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);

        Assert.Equal(IdempotencyBeginKind.Started, begin.Kind);
        var entry = Assert.Single(kv.Data);
        Assert.Equal("idem:7:11:k1", entry.Key);
        Assert.Equal(TimeSpan.FromMinutes(2), entry.Value.Ttl);
    }

    [Fact]
    public async Task Same_key_while_in_progress_reports_in_progress()
    {
        var (store, _) = Make();
        await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        var second = await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        Assert.Equal(IdempotencyBeginKind.InProgress, second.Kind);
    }

    [Fact]
    public async Task Same_key_with_a_different_body_is_a_key_reuse()
    {
        var (store, _) = Make();
        await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        var second = await store.BeginAsync(Sample.Context, "k1", "hash-b", CancellationToken.None);
        Assert.Equal(IdempotencyBeginKind.KeyReuse, second.Kind);
    }

    [Fact]
    public async Task Completed_request_replays_the_stored_response_and_keeps_it_for_24_hours()
    {
        var (store, kv) = Make();
        await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        await store.CompleteAsync(Sample.Context, "k1", Response, CancellationToken.None);

        Assert.Equal(TimeSpan.FromHours(24), kv.Data["idem:7:11:k1"].Ttl);
        var replay = await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        Assert.Equal(IdempotencyBeginKind.Replay, replay.Kind);
        Assert.Equal(Response, replay.Replay);
    }

    [Fact]
    public async Task Completed_key_with_a_different_body_is_still_a_key_reuse()
    {
        var (store, _) = Make();
        await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        await store.CompleteAsync(Sample.Context, "k1", Response, CancellationToken.None);
        var other = await store.BeginAsync(Sample.Context, "k1", "hash-b", CancellationToken.None);
        Assert.Equal(IdempotencyBeginKind.KeyReuse, other.Kind);
    }

    [Fact]
    public async Task Abort_releases_the_key_so_the_client_can_retry()
    {
        var (store, kv) = Make();
        await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        await store.AbortAsync(Sample.Context, "k1", CancellationToken.None);

        Assert.Empty(kv.Data);
        var retry = await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        Assert.Equal(IdempotencyBeginKind.Started, retry.Kind);
    }

    [Fact]
    public async Task Keys_are_scoped_by_tenant_and_user()
    {
        var (store, kv) = Make();
        await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        var otherUser = await store.BeginAsync(new TenantContext(7, 3, 12), "k1", "hash-a", CancellationToken.None);
        var otherTenant = await store.BeginAsync(new TenantContext(8, 3, 11), "k1", "hash-a", CancellationToken.None);

        Assert.Equal(IdempotencyBeginKind.Started, otherUser.Kind);
        Assert.Equal(IdempotencyBeginKind.Started, otherTenant.Kind);
        Assert.Equal(3, kv.Data.Count);
    }

    [Fact]
    public async Task Stored_record_holds_only_response_fields_and_no_demographics()
    {
        var (store, kv) = Make();
        await store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None);
        await store.CompleteAsync(Sample.Context, "k1", Response, CancellationToken.None);

        var json = kv.Data["idem:7:11:k1"].Value;
        using var doc = JsonDocument.Parse(json);
        var names = doc.RootElement.GetProperty("Response").EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(
            new[] { "BarcodeStatus", "BillNo", "DueAmount", "EncounterId", "NetAmount", "PaidAmount", "SubjectEncounterNo", "SubjectId" },
            names);
        Assert.DoesNotContain("Patient", json);
        Assert.DoesNotContain("FirstName", json);
    }

    [Fact]
    public async Task Complete_without_a_reservation_fails_rather_than_inventing_one()
    {
        var (store, _) = Make();
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.CompleteAsync(Sample.Context, "missing", Response, CancellationToken.None));
    }

    [Fact]
    public async Task Redis_failure_is_thrown_to_the_caller()
    {
        var (store, kv) = Make();
        kv.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.BeginAsync(Sample.Context, "k1", "hash-a", CancellationToken.None));
    }
}

public class HandlerRedisFailureTests
{
    private sealed class FailingIdempotency(bool failBegin = false, bool failComplete = false, bool failAbort = false) : IIdempotencyStore
    {
        public Task<IdempotencyBegin> BeginAsync(TenantContext context, string key, string requestHash, CancellationToken ct) =>
            failBegin ? throw new InvalidOperationException("down") : Task.FromResult(new IdempotencyBegin(IdempotencyBeginKind.Started));

        public Task CompleteAsync(TenantContext context, string key, RegistrationResponse response, CancellationToken ct) =>
            failComplete ? throw new InvalidOperationException("down") : Task.CompletedTask;

        public Task AbortAsync(TenantContext context, string key, CancellationToken ct) =>
            failAbort ? throw new InvalidOperationException("down") : Task.CompletedTask;
    }

    private static RegisterPatientHandler Handler(
        IIdempotencyStore idempotency, FakeStore? store = null, FakeDuplicates? duplicates = null) =>
        new(new FakeUser(Sample.Context, Permissions.Create), new FakePricing(), duplicates ?? new FakeDuplicates(),
            store ?? new FakeStore(), idempotency, new FakeEvents(), new FixedTime(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RegisterPatientHandler>.Instance);

    [Fact]
    public async Task Redis_down_at_reservation_refuses_the_registration_and_runs_nothing()
    {
        var store = new FakeStore();
        var result = await Handler(new FailingIdempotency(failBegin: true), store)
            .HandleAsync(Sample.Request(), "k1", CancellationToken.None);

        Assert.Equal(ErrorKind.DependencyUnavailable, result.Error!.Kind);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Redis_down_when_completing_still_returns_the_committed_registration()
    {
        var store = new FakeStore();
        var result = await Handler(new FailingIdempotency(failComplete: true), store)
            .HandleAsync(Sample.Request(), "k1", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, store.Calls);
    }

    [Fact]
    public async Task Redis_down_when_releasing_after_a_duplicate_keeps_the_duplicate_error()
    {
        var result = await Handler(
                new FailingIdempotency(failAbort: true), duplicates: new FakeDuplicates(DuplicateOutcome.SamePatientExists))
            .HandleAsync(Sample.Request(), "k1", CancellationToken.None);

        Assert.Equal(ErrorKind.Duplicate, result.Error!.Kind);
    }

    [Fact]
    public async Task Redis_down_when_releasing_after_a_store_failure_keeps_the_original_failure()
    {
        var result = await Handler(new FailingIdempotency(failAbort: true), new FakeStore(fail: true))
            .HandleAsync(Sample.Request(), "k1", CancellationToken.None);

        Assert.Equal(ErrorKind.Unexpected, result.Error!.Kind);
    }
}
