using Registration.Domain;

namespace Registration.Application;

/// <summary>Authenticated caller. Backed by validated token claims in the API layer.</summary>
public interface ICurrentUser
{
    TenantContext? Context { get; }
    bool HasPermission(string permission);
}

public static class Permissions
{
    // Names are proposed; legacy permission rules are not known (docs/registration-contract.md).
    public const string Create = "registration.create";
    public const string DuplicateCheck = "registration.duplicate-check";
}

/// <summary>Catalog facts returned by pGetRegistrationServiceDetails, needed to build the bill.</summary>
public sealed record ServiceCatalogInfo(
    string ServiceId,
    string ServiceCode,
    string ServiceName,
    int DepartmentNo,
    string? DepartmentName,
    int PriceListNo,
    bool IsDiscountable,
    bool IsFreeService,
    bool IsQuantityChange,
    bool IsAmountEditable,
    bool IsOutsource,
    bool HasComponents,
    bool IsAllowZeroBilling,
    bool IsMaternalInfo,
    bool IsNewBornScreening,
    string? CptCode,
    string? LoincCode,
    string? NonOrderableGroups,
    string? GroupContainingAnalytes,
    string? AnalyteExistsInGroups);

/// <param name="Discount">Per-unit discount value as returned by the price procedure (percent or amount per DiscountType).</param>
/// <param name="DiscountType">"P" percent, "A" amount, as returned by the procedure; empty means amount.</param>
public sealed record PricedLine(
    int ServiceNo,
    string ServiceType,
    int Quantity,
    decimal Rate,
    decimal Amount,
    decimal Discount,
    string DiscountType,
    decimal Net,
    ServiceCatalogInfo Info);

/// <param name="Discount">Gross minus net: the total discount implied by the procedure's per-line nets.</param>
public sealed record PricedOrder(
    IReadOnlyList<PricedLine> Lines, decimal Gross, decimal Discount, decimal RoundOff, decimal Net);

public sealed record PricingRequest(
    IReadOnlyList<ServiceLineDto> Services, string? ReferralType, int? CustomerNo, int? DoctorNo, int? PriceListNo);

/// <summary>
/// Server-side pricing. Implementations must return a failure, never a guessed price, when pricing
/// cannot be determined.
/// </summary>
public interface IPricingService
{
    Task<Result<PricedOrder>> PriceAsync(TenantContext context, PricingRequest request, CancellationToken ct);
}

/// <summary>Outcomes mirror pGetURNIDValidation_101 (docs/api-contract.md).</summary>
public enum DuplicateOutcome
{
    None = 0,
    SamePatientExists = 1,
    VisitWithin24Hours = 2,
    VisitBetween6And24Hours = 3,
    VisitWithin6Hours = 4,
}

public interface IDuplicateChecker
{
    Task<DuplicateOutcome> CheckAsync(
        TenantContext context, string identifierType, string identifierValue, long? existingSubjectNo, CancellationToken ct);
}

public sealed record StoredRegistration(
    long SubjectEncounterNo,
    string SubjectId,
    string EncounterId,
    string BillNo,
    decimal PaidAmount,
    decimal DueAmount,
    string BarcodeStatus);

/// <summary>
/// Persists one registration in a single transaction (subject, order, bill). Implementations either
/// commit everything or throw with nothing written.
/// </summary>
public interface IRegistrationStore
{
    Task<StoredRegistration> RegisterAsync(
        TenantContext context, RegisterPatientRequest request, PricedOrder pricing, CancellationToken ct);
}

public enum IdempotencyBeginKind
{
    Started,
    Replay,
    KeyReuse,
    InProgress,
}

public sealed record IdempotencyBegin(IdempotencyBeginKind Kind, RegistrationResponse? Replay = null);

/// <summary>
/// Keys are scoped by tenant and user. Redis is the approved store (docs/decisions.md #20); only a
/// test double exists until Step 7.
/// </summary>
public interface IIdempotencyStore
{
    Task<IdempotencyBegin> BeginAsync(TenantContext context, string key, string requestHash, CancellationToken ct);
    Task CompleteAsync(TenantContext context, string key, RegistrationResponse response, CancellationToken ct);
    Task AbortAsync(TenantContext context, string key, CancellationToken ct);
}

public sealed record RegistrationCompleted(int TenantNo, int TenantBranchNo, long SubjectEncounterNo, DateTimeOffset OccurredAt);

/// <summary>Broker-agnostic. Implementations must not throw after commit and must record delivery failures.</summary>
public interface IEventPublisher
{
    Task PublishAsync(RegistrationCompleted evt, CancellationToken ct);
}
