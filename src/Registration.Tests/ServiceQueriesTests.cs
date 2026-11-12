using Registration.Application;
using Registration.Domain;

namespace Registration.Tests;

public class ServiceQueriesTests
{
    private sealed class FakeCatalog(params ServiceSearchItem[] items) : IServiceCatalog
    {
        public string? LastText { get; private set; }

        public Task<IReadOnlyList<ServiceSearchItem>> SearchAsync(TenantContext context, string text, CancellationToken ct)
        {
            LastText = text;
            return Task.FromResult<IReadOnlyList<ServiceSearchItem>>(items);
        }
    }

    private static ServiceQueries Make(
        FakeCatalog? catalog = null, FakePricing? pricing = null, FakeUser? user = null) =>
        new(user ?? new FakeUser(Sample.Context, Permissions.Create), catalog ?? new FakeCatalog(), pricing ?? new FakePricing());

    [Fact]
    public async Task Search_returns_supported_types_and_drops_consumables()
    {
        var catalog = new FakeCatalog(
            new ServiceSearchItem("ANA", 1, "A1", "Analyte", null, null),
            new ServiceSearchItem("GRP", 2, "G1", "Group", null, null),
            new ServiceSearchItem("PRO", 3, "P1", "Profile", null, null),
            new ServiceSearchItem("CON", 4, "C1", "Consumable", null, null));
        var result = await Make(catalog).SearchAsync(" syn ", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(["ANA", "GRP", "PRO"], result.Value!.Select(i => i.ServiceType));
        Assert.Equal("syn", catalog.LastText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a")]
    public async Task Search_rejects_text_that_is_too_short(string? text)
    {
        var result = await Make().SearchAsync(text, CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task Search_rejects_text_that_is_too_long()
    {
        var result = await Make().SearchAsync(new string('x', 81), CancellationToken.None);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
    }

    [Fact]
    public async Task Search_and_preview_need_the_create_permission_and_a_tenant_context()
    {
        var noPermission = Make(user: new FakeUser(Sample.Context));
        var noContext = Make(user: new FakeUser(null, Permissions.Create));

        Assert.Equal(ErrorKind.Forbidden, (await noPermission.SearchAsync("syn", CancellationToken.None)).Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, (await noContext.SearchAsync("syn", CancellationToken.None)).Error!.Kind);
        Assert.Equal(ErrorKind.Forbidden, (await noPermission.PreviewAsync(Preview(), CancellationToken.None)).Error!.Kind);
    }

    private static PricePreviewRequest Preview(params ServiceLineDto[] lines) =>
        new(lines.Length == 0 ? [new ServiceLineDto(101, "ANA", 1, false)] : lines, null, null, null, null);

    [Fact]
    public async Task Preview_returns_server_prices_per_line_and_totals()
    {
        var pricing = new FakePricing(Result<PricedOrder>.Ok(Sample.Order(rate: 100m, net: 90m)));
        var result = await Make(pricing: pricing).PreviewAsync(Preview(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(result.Value!.Lines);
        Assert.Equal((100m, 10m, 90m), (line.Rate, line.Discount, line.Net));
        Assert.Equal((100m, 10m, 90m), (result.Value.Gross, result.Value.Discount, result.Value.Net));
    }

    [Fact]
    public async Task Preview_passes_the_referral_inputs_to_pricing()
    {
        var pricing = new FakePricing();
        var request = new PricePreviewRequest([new ServiceLineDto(101, "ANA", 1, false)], "CLI", 12, 4, 9);
        await Make(pricing: pricing).PreviewAsync(request, CancellationToken.None);

        Assert.Equal(("CLI", 12, 4, 9), (pricing.LastRequest!.ReferralType, pricing.LastRequest.CustomerNo,
            pricing.LastRequest.DoctorNo, pricing.LastRequest.PriceListNo));
    }

    [Fact]
    public async Task Preview_rejects_bad_input_without_calling_pricing()
    {
        var pricing = new FakePricing();
        var queries = Make(pricing: pricing);
        var cases = new[]
        {
            Preview(new ServiceLineDto(0, "ANA", 1, false)),
            Preview(new ServiceLineDto(101, "CON", 1, false)),
            Preview(new ServiceLineDto(101, "ANA", 2, false)),
            Preview(new ServiceLineDto(101, "ANA", 1, false), new ServiceLineDto(101, "ANA", 1, false)),
            new PricePreviewRequest([new ServiceLineDto(101, "ANA", 1, false)], "CLI", null, null, null),
            new PricePreviewRequest([], null, null, null, null),
        };
        foreach (var bad in cases)
            Assert.Equal(ErrorKind.Validation, (await queries.PreviewAsync(bad, CancellationToken.None)).Error!.Kind);

        Assert.Equal(0, pricing.Calls);
    }

    [Fact]
    public async Task Preview_returns_the_pricing_failure_as_is()
    {
        var failure = Result<PricedOrder>.Fail(new Error(ErrorKind.Validation, "service-unavailable", "x"));
        var result = await Make(pricing: new FakePricing(failure)).PreviewAsync(Preview(), CancellationToken.None);
        Assert.Equal("service-unavailable", result.Error!.Code);
    }
}
