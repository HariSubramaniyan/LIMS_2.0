using Registration.Domain;

namespace Registration.Application;

/// <summary>One orderable service from the service master (pGetServicesAutoComplete).</summary>
public sealed record ServiceSearchItem(
    string ServiceType, int ServiceNo, string ServiceCode, string ServiceName, string? DisplayText, string? CptCode);

public interface IServiceCatalog
{
    Task<IReadOnlyList<ServiceSearchItem>> SearchAsync(TenantContext context, string text, CancellationToken ct);
}

public sealed record PricePreviewRequest(
    IReadOnlyList<ServiceLineDto> Services, string? ReferralType, int? ReferringClientNo, int? DoctorNo, int? PriceListNo);

public sealed record PricePreviewLine(
    int ServiceNo, string ServiceType, string ServiceCode, string ServiceName, decimal Rate, decimal Discount, decimal Net);

public sealed record PricePreviewResponse(IReadOnlyList<PricePreviewLine> Lines, decimal Gross, decimal Discount, decimal Net);

/// <summary>Service search and price preview for the registration page. Read-only; no registration is created.</summary>
public sealed class ServiceQueries(ICurrentUser user, IServiceCatalog catalog, IPricingService pricing)
{
    public const int MinSearchLength = 2;
    public const int MaxSearchLength = 80;
    public const int MaxPreviewServices = 50;

    // Consumables (CON) come back from the legacy search but the price procedure has no branch for them.
    private static readonly string[] SupportedTypes = ["ANA", "GRP", "PRO"];

    public async Task<Result<IReadOnlyList<ServiceSearchItem>>> SearchAsync(string? text, CancellationToken ct)
    {
        var context = user.Context;
        if (context is null || !user.HasPermission(Permissions.Create))
            return Result<IReadOnlyList<ServiceSearchItem>>.Fail(
                new Error(ErrorKind.Forbidden, "forbidden", "Not allowed to search services."));

        var term = text?.Trim() ?? "";
        if (term.Length < MinSearchLength || term.Length > MaxSearchLength)
            return Result<IReadOnlyList<ServiceSearchItem>>.Fail(new Error(
                ErrorKind.Validation, "validation-failed", "The request is not valid.",
                new Dictionary<string, string[]>
                {
                    ["search"] = [$"length must be {MinSearchLength} to {MaxSearchLength}"],
                }));

        var found = await catalog.SearchAsync(context, term, ct);
        IReadOnlyList<ServiceSearchItem> supported = found.Where(i => SupportedTypes.Contains(i.ServiceType)).ToList();
        return Result<IReadOnlyList<ServiceSearchItem>>.Ok(supported);
    }

    public async Task<Result<PricePreviewResponse>> PreviewAsync(PricePreviewRequest? request, CancellationToken ct)
    {
        var context = user.Context;
        if (context is null || !user.HasPermission(Permissions.Create))
            return Result<PricePreviewResponse>.Fail(
                new Error(ErrorKind.Forbidden, "forbidden", "Not allowed to price services."));

        var errors = new Dictionary<string, string[]>();
        if (request?.Services is null || request.Services.Count == 0)
            errors["services"] = ["at least one service is required"];
        else
        {
            if (request.Services.Count > MaxPreviewServices) errors["services"] = [$"at most {MaxPreviewServices} services"];
            for (var i = 0; i < request.Services.Count; i++)
            {
                var s = request.Services[i];
                if (s is null || s.ServiceNo <= 0) errors[$"services[{i}].serviceNo"] = ["must be positive"];
                else if (!SupportedTypes.Contains(s.ServiceType)) errors[$"services[{i}].serviceType"] = ["must be ANA, GRP or PRO"];
                else if (s.Quantity != 1) errors[$"services[{i}].quantity"] = ["only quantity 1 is supported yet"];
            }
            if (request.Services.Where(s => s is not null).GroupBy(s => (s.ServiceType, s.ServiceNo)).Any(g => g.Count() > 1))
                errors["services"] = ["each service can be listed once"];
        }
        if (request?.ReferralType is { Length: > 20 }) errors["referralType"] = ["max length 20"];
        if (string.Equals(request?.ReferralType, "CLI", StringComparison.Ordinal) && request?.ReferringClientNo is null)
            errors["referringClientNo"] = ["required for a client referral"];
        if (errors.Count > 0)
            return Result<PricePreviewResponse>.Fail(
                new Error(ErrorKind.Validation, "validation-failed", "The request is not valid.", errors));

        var priced = await pricing.PriceAsync(
            context,
            new PricingRequest(request!.Services, request.ReferralType, request.ReferringClientNo, request.DoctorNo, request.PriceListNo),
            ct);
        if (!priced.IsSuccess) return Result<PricePreviewResponse>.Fail(priced.Error!);

        var order = priced.Value!;
        var lines = order.Lines
            .Select(l => new PricePreviewLine(l.ServiceNo, l.ServiceType, l.Info.ServiceCode, l.Info.ServiceName, l.Rate, l.Rate - l.Net, l.Net))
            .ToList();
        return Result<PricePreviewResponse>.Ok(new PricePreviewResponse(lines, order.Gross, order.Discount, order.Net));
    }
}
