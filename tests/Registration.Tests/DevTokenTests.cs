using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Registration.Api;
using Registration.Application;
using Registration.DevTokens;

namespace Registration.Tests;

// Synthetic data only. The tool signs, the API's DevAuth validates: these tests keep the two in step.

public class DevTokenTests
{
    private static readonly string Key = DevTokenIssuer.NewKey();
    private static readonly DateTimeOffset Now = new(2026, 11, 12, 9, 0, 0, TimeSpan.Zero);

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static DevTokenRequest Request(int minutes = 30, params string[] permissions) =>
        new(2, 3, 4, minutes, permissions.Length == 0 ? DevTokenIssuer.KnownPermissions : permissions);

    private static string Issue(DevTokenRequest? r = null, string? key = null, string env = "Development", DateTimeOffset? at = null) =>
        DevTokenIssuer.Issue(r ?? Request(), key ?? Key, env, new Clock(at ?? DateTimeOffset.UtcNow));

    private static Task<TokenValidationResult> Validate(string token, string? key = null) =>
        new JsonWebTokenHandler().ValidateTokenAsync(token, DevAuth.Parameters(DevAuth.KeyFrom(key ?? Key)));

    [Fact]
    public async Task Issued_token_validates_in_the_api_and_maps_to_the_tenant_context()
    {
        var result = await Validate(Issue());
        Assert.True(result.IsValid);

        var http = new DefaultHttpContext { User = new ClaimsPrincipal(result.ClaimsIdentity) };
        var user = new ClaimsCurrentUser(new HttpContextAccessor { HttpContext = http });
        Assert.Equal(new Registration.Domain.TenantContext(2, 3, 4), user.Context);
        Assert.True(user.HasPermission(Permissions.Create));
        Assert.True(user.HasPermission(Permissions.DuplicateCheck));
    }

    [Fact]
    public async Task Only_the_requested_permissions_are_granted()
    {
        var result = await Validate(Issue(Request(30, "registration.create")));
        var http = new DefaultHttpContext { User = new ClaimsPrincipal(result.ClaimsIdentity) };
        var user = new ClaimsCurrentUser(new HttpContextAccessor { HttpContext = http });
        Assert.True(user.HasPermission(Permissions.Create));
        Assert.False(user.HasPermission(Permissions.DuplicateCheck));
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var result = await Validate(Issue(key: DevTokenIssuer.NewKey()));
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var result = await Validate(Issue(at: DateTimeOffset.UtcNow.AddHours(-3)));
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Token_lifetime_matches_the_requested_minutes()
    {
        var token = new JsonWebTokenHandler().ReadJsonWebToken(Issue(Request(45), at: Now));
        Assert.Equal(TimeSpan.FromMinutes(45), token.ValidTo - token.ValidFrom);
    }

    [Fact]
    public void Issuer_refuses_outside_development()
    {
        Assert.Throws<InvalidOperationException>(() => Issue(env: "Production"));
        Assert.Throws<InvalidOperationException>(() => Issue(env: ""));
        Assert.Throws<InvalidOperationException>(() => DevTokenIssuer.Issue(Request(), Key, null, TimeProvider.System));
    }

    [Fact]
    public void Issuer_has_no_built_in_key_and_rejects_weak_ones()
    {
        Assert.Throws<InvalidOperationException>(() => Issue(key: ""));
        Assert.Throws<InvalidOperationException>(() => DevTokenIssuer.Issue(Request(), null, "Development", TimeProvider.System));
        Assert.Throws<InvalidOperationException>(() => Issue(key: Convert.ToBase64String(new byte[16])));
        Assert.Throws<InvalidOperationException>(() => Issue(key: "not base64!"));
    }

    [Theory]
    [InlineData(0, 3, 4, 30)]
    [InlineData(2, 0, 4, 30)]
    [InlineData(2, 3, -1, 30)]
    [InlineData(2, 3, 4, 0)]
    [InlineData(2, 3, 4, 121)]
    public void Issuer_rejects_non_positive_numbers_and_long_lifetimes(int tenant, int branch, int user, int minutes)
    {
        Assert.Throws<ArgumentException>(() =>
            DevTokenIssuer.Issue(new DevTokenRequest(tenant, branch, user, minutes, ["registration.create"]), Key, "Development", TimeProvider.System));
    }

    [Fact]
    public void Issuer_rejects_unknown_permissions()
    {
        Assert.Throws<ArgumentException>(() => Issue(Request(30, "registration.admin")));
    }

    [Fact]
    public void Generated_keys_are_valid_and_different_each_time()
    {
        var a = DevTokenIssuer.NewKey();
        var b = DevTokenIssuer.NewKey();
        Assert.NotEqual(a, b);
        Assert.True(Convert.FromBase64String(a).Length >= DevTokenIssuer.MinimumKeyBytes);
    }

    [Fact]
    public void Api_accepts_a_development_key_only_in_development()
    {
        Assert.Null(DevAuth.KeyFromConfiguration(null, isDevelopment: false));
        Assert.Null(DevAuth.KeyFromConfiguration("  ", isDevelopment: true));
        Assert.NotNull(DevAuth.KeyFromConfiguration(Key, isDevelopment: true));
        Assert.Throws<InvalidOperationException>(() => DevAuth.KeyFromConfiguration(Key, isDevelopment: false));
    }

    [Fact]
    public void Issuer_and_audience_constants_match_between_tool_and_api()
    {
        Assert.Equal(DevAuth.Issuer, DevTokenIssuer.Issuer);
        Assert.Equal(DevAuth.Audience, DevTokenIssuer.Audience);
        Assert.Equal(DevAuth.MinimumKeyBytes, DevTokenIssuer.MinimumKeyBytes);
    }
}
