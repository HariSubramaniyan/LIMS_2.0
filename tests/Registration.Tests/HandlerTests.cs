using Microsoft.Extensions.Logging.Abstractions;
using Registration.Application;

namespace Registration.Tests;

public class HandlerTests
{
    private sealed class Rig
    {
        public FakePricing Pricing = new();
        public FakeDuplicates Duplicates = new();
        public FakeStore Store = new();
        public FakeIdempotency Idempotency = new();
        public FakeEvents Events = new();
        public FakeUser User = new(Sample.Context, Permissions.Create);

        public RegisterPatientHandler Handler() =>
            new(User, Pricing, Duplicates, Store, Idempotency, Events, new FixedTime(), NullLogger<RegisterPatientHandler>.Instance);
    }

    [Fact]
    public async Task Successful_registration_returns_server_values_and_publishes_one_event()
    {
        var rig = new Rig();
        var result = await rig.Handler().HandleAsync(Sample.Request(), "key-1", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(100m, result.Value!.NetAmount);
        Assert.Equal(0m, result.Value.DueAmount);
        var evt = Assert.Single(rig.Events.Published);
        Assert.Equal(Sample.Context.TenantNo, evt.TenantNo);
        Assert.Equal(Sample.Context.TenantBranchNo, evt.TenantBranchNo);
    }

    [Fact]
    public async Task Tenant_branch_and_user_come_from_the_token_context()
    {
        var rig = new Rig();
        await rig.Handler().HandleAsync(Sample.Request(), "key-1", CancellationToken.None);
        Assert.Equal(Sample.Context, rig.Store.LastContext);
    }

    [Fact]
    public async Task Caller_without_permission_is_forbidden_and_nothing_runs()
    {
        var rig = new Rig { User = new FakeUser(Sample.Context) };
        var result = await rig.Handler().HandleAsync(Sample.Request(), "key-1", CancellationToken.None);

        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
        Assert.Equal(0, rig.Store.Calls);
        Assert.Equal(0, rig.Pricing.Calls);
    }

    [Fact]
    public async Task Missing_tenant_context_is_forbidden()
    {
        var rig = new Rig { User = new FakeUser(null, Permissions.Create) };
        var result = await rig.Handler().HandleAsync(Sample.Request(), "key-1", CancellationToken.None);
        Assert.Equal(ErrorKind.Forbidden, result.Error!.Kind);
    }

    [Fact]
    public async Task Missing_idempotency_key_is_a_validation_error()
    {
        var rig = new Rig();
        var result = await rig.Handler().HandleAsync(Sample.Request(), null, CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("Idempotency-Key", result.Error.Fields!.Keys);
    }

    [Fact]
    public async Task Invalid_request_is_rejected_before_any_work()
    {
        var rig = new Rig();
        var bad = Sample.Request(p => p with { FirstName = "" });
        var result = await rig.Handler().HandleAsync(bad, "key-1", CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal(0, rig.Store.Calls);
    }

    [Theory]
    [InlineData(DuplicateOutcome.SamePatientExists)]
    [InlineData(DuplicateOutcome.VisitWithin24Hours)]
    [InlineData(DuplicateOutcome.VisitBetween6And24Hours)]
    [InlineData(DuplicateOutcome.VisitWithin6Hours)]
    public async Task Duplicate_outcomes_conflict_and_release_the_key(DuplicateOutcome outcome)
    {
        var rig = new Rig { Duplicates = new FakeDuplicates(outcome) };
        var result = await rig.Handler().HandleAsync(Sample.Request(), "key-1", CancellationToken.None);

        Assert.Equal(ErrorKind.Duplicate, result.Error!.Kind);
        Assert.Equal(((int)outcome).ToString(), result.Error.Fields!["outcome"][0]);
        Assert.Equal(0, rig.Store.Calls);
        Assert.Equal(1, rig.Idempotency.Aborts);
    }

    [Fact]
    public async Task Pricing_failure_is_returned_not_guessed()
    {
        var failure = Result<PricedOrder>.Fail(new Error(ErrorKind.PricingUnavailable, "pricing-unavailable", "no price"));
        var rig = new Rig { Pricing = new FakePricing(failure) };
        var result = await rig.Handler().HandleAsync(Sample.Request(), "key-1", CancellationToken.None);

        Assert.Equal(ErrorKind.PricingUnavailable, result.Error!.Kind);
        Assert.Equal(0, rig.Store.Calls);
    }

    [Fact]
    public async Task Payment_above_the_server_net_amount_is_rejected()
    {
        var rig = new Rig();
        var request = Sample.Request(payment: new PaymentDto("Cash", 100.01m, null));
        var result = await rig.Handler().HandleAsync(request, "key-1", CancellationToken.None);

        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Contains("payment.amount", result.Error.Fields!.Keys);
        Assert.Equal(0, rig.Store.Calls);
    }

    [Fact]
    public async Task Replay_with_the_same_key_and_body_returns_the_original_without_a_second_registration()
    {
        var rig = new Rig();
        var handler = rig.Handler();
        var first = await handler.HandleAsync(Sample.Request(), "key-1", CancellationToken.None);
        var second = await handler.HandleAsync(Sample.Request(), "key-1", CancellationToken.None);

        Assert.Equal(first.Value, second.Value);
        Assert.Equal(1, rig.Store.Calls);
        Assert.Single(rig.Events.Published);
    }

    [Fact]
    public async Task Same_key_with_a_different_body_is_a_key_reuse_conflict()
    {
        var rig = new Rig();
        var handler = rig.Handler();
        await handler.HandleAsync(Sample.Request(), "key-1", CancellationToken.None);
        var other = Sample.Request(p => p with { FirstName = "Other" });
        var result = await handler.HandleAsync(other, "key-1", CancellationToken.None);

        Assert.Equal(ErrorKind.IdempotencyKeyReuse, result.Error!.Kind);
        Assert.Equal(1, rig.Store.Calls);
    }

    [Fact]
    public async Task Store_failure_hides_details_releases_the_key_and_allows_a_retry()
    {
        var rig = new Rig { Store = new FakeStore(fail: true) };
        var handler = rig.Handler();
        var result = await handler.HandleAsync(Sample.Request(), "key-1", CancellationToken.None);

        Assert.Equal(ErrorKind.Unexpected, result.Error!.Kind);
        Assert.DoesNotContain("internal detail", result.Error.Message);
        Assert.Equal(1, rig.Idempotency.Aborts);
        Assert.Empty(rig.Events.Published);

        rig.Store = new FakeStore();
        var retry = await rig.Handler().HandleAsync(Sample.Request(), "key-1", CancellationToken.None);
        Assert.True(retry.IsSuccess);
    }

    [Fact]
    public async Task Cancellation_releases_the_key_and_propagates()
    {
        var rig = new Rig();
        using var cts = new CancellationTokenSource();
        rig.Store = new FakeStore();
        var handler = new RegisterPatientHandler(
            rig.User, rig.Pricing, new CancellingDuplicates(cts), rig.Store, rig.Idempotency, rig.Events, new FixedTime(),
            NullLogger<RegisterPatientHandler>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => handler.HandleAsync(Sample.Request(), "key-1", cts.Token));
        Assert.Equal(1, rig.Idempotency.Aborts);
    }

    private sealed class CancellingDuplicates(CancellationTokenSource cts) : IDuplicateChecker
    {
        public Task<DuplicateOutcome> CheckAsync(
            Registration.Domain.TenantContext context, string identifierType, string identifierValue,
            long? existingSubjectNo, CancellationToken ct)
        {
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(DuplicateOutcome.None);
        }
    }

    [Fact]
    public async Task Pricing_receives_the_visit_referral_inputs_from_the_request_not_tenant_data()
    {
        var rig = new Rig();
        var request = Sample.Request() with
        {
            Visit = Sample.Request().Visit with { ReferralType = "CLI", ReferringClientNo = 12, DoctorNo = 4, PriceListNo = 9 },
        };
        await rig.Handler().HandleAsync(request, "key-1", CancellationToken.None);

        var priced = rig.Pricing.LastRequest!;
        Assert.Equal("CLI", priced.ReferralType);
        Assert.Equal(12, priced.CustomerNo);
        Assert.Equal(4, priced.DoctorNo);
        Assert.Equal(9, priced.PriceListNo);
        Assert.Equal(("ANA", 101), (priced.Services[0].ServiceType, priced.Services[0].ServiceNo));
    }
}
