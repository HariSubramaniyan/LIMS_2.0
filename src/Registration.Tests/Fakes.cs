using Registration.Application;
using Registration.Domain;

namespace Registration.Tests;

// Synthetic data only. These doubles stand in for the SQL, idempotency and eventing adapters.

internal static class Sample
{
    public static readonly DateOnly Today = new(2026, 11, 12);
    public static readonly TenantContext Context = new(TenantNo: 7, TenantBranchNo: 3, UserNo: 11);

    public static RegisterPatientRequest Request(
        Func<PatientDto, PatientDto>? patient = null,
        IReadOnlyList<ServiceLineDto>? services = null,
        PaymentDto? payment = null) =>
        new(
            patient?.Invoke(DefaultPatient) ?? DefaultPatient,
            new VisitDto("OP", null, null, null, null, null, null, null),
            services ?? [new ServiceLineDto(101, "ANA", 1, false)],
            payment ?? new PaymentDto("Cash", 100m, null),
            null);

    public static readonly ServiceCatalogInfo Catalog = new(
        "ANA101", "A101", "Synthetic test", 5, "Biochemistry", 9, true, false, false, false, false, false, false,
        false, false, null, null, null, null, null);

    public static PricedLine Line(decimal rate = 100m, decimal net = 100m, decimal discount = 0m) =>
        new(101, "ANA", 1, rate, rate, discount, "A", net, Catalog);

    public static PricedOrder Order(decimal rate = 100m, decimal net = 100m) =>
        PriceCalculator.Totals([Line(rate, net, rate - net)]);

    public static readonly PatientDto DefaultPatient = new(
        null, "Mr", "Test", null, "Patient", "Male", new DateOnly(1990, 1, 1), null, null,
        "5550100", null, [new IdentifierDto("PASS", "SYN-0001")], null, null);
}

internal sealed class FakeUser(TenantContext? context, params string[] permissions) : ICurrentUser
{
    public TenantContext? Context { get; } = context;
    public bool HasPermission(string permission) => permissions.Contains(permission);
}

internal sealed class FakePricing(Result<PricedOrder>? result = null) : IPricingService
{
    public int Calls { get; private set; }

    public PricingRequest? LastRequest { get; private set; }

    public Task<Result<PricedOrder>> PriceAsync(TenantContext context, PricingRequest request, CancellationToken ct)
    {
        Calls++;
        LastRequest = request;
        return Task.FromResult(result ?? Result<PricedOrder>.Ok(Sample.Order()));
    }
}

internal sealed class FakeDuplicates(DuplicateOutcome outcome = DuplicateOutcome.None) : IDuplicateChecker
{
    public Task<DuplicateOutcome> CheckAsync(
        TenantContext context, string identifierType, string identifierValue, long? existingSubjectNo, CancellationToken ct) =>
        Task.FromResult(outcome);
}

internal sealed class FakeStore(bool fail = false) : IRegistrationStore
{
    public int Calls { get; private set; }
    public TenantContext? LastContext { get; private set; }

    public Task<StoredRegistration> RegisterAsync(
        TenantContext context, RegisterPatientRequest request, PricedOrder pricing, CancellationToken ct)
    {
        Calls++;
        LastContext = context;
        if (fail) throw new InvalidOperationException("synthetic database failure with internal detail");
        return Task.FromResult(new StoredRegistration(
            1000 + Calls, "SUB1", "VST1", "BLL1", request.Payment.Amount, pricing.Net - request.Payment.Amount, "NotRequested"));
    }
}

internal sealed class FakeIdempotency : IIdempotencyStore
{
    private readonly Dictionary<string, (string Hash, RegistrationResponse? Response)> entries = [];
    public int Aborts { get; private set; }

    public Task<IdempotencyBegin> BeginAsync(TenantContext context, string key, string requestHash, CancellationToken ct)
    {
        var scoped = $"{context.TenantNo}:{context.UserNo}:{key}";
        if (!entries.TryGetValue(scoped, out var existing))
        {
            entries[scoped] = (requestHash, null);
            return Task.FromResult(new IdempotencyBegin(IdempotencyBeginKind.Started));
        }
        if (existing.Hash != requestHash) return Task.FromResult(new IdempotencyBegin(IdempotencyBeginKind.KeyReuse));
        return Task.FromResult(existing.Response is null
            ? new IdempotencyBegin(IdempotencyBeginKind.InProgress)
            : new IdempotencyBegin(IdempotencyBeginKind.Replay, existing.Response));
    }

    public Task CompleteAsync(TenantContext context, string key, RegistrationResponse response, CancellationToken ct)
    {
        var scoped = $"{context.TenantNo}:{context.UserNo}:{key}";
        entries[scoped] = (entries[scoped].Hash, response);
        return Task.CompletedTask;
    }

    public Task AbortAsync(TenantContext context, string key, CancellationToken ct)
    {
        Aborts++;
        entries.Remove($"{context.TenantNo}:{context.UserNo}:{key}");
        return Task.CompletedTask;
    }
}

internal sealed class FakeEvents : IEventPublisher
{
    public List<RegistrationCompleted> Published { get; } = [];

    public Task PublishAsync(RegistrationCompleted evt, CancellationToken ct)
    {
        Published.Add(evt);
        return Task.CompletedTask;
    }
}

internal sealed class FixedTime : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);
}
