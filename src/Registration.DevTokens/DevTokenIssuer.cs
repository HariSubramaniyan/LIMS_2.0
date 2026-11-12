using System.Security.Claims;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Registration.DevTokens;

public sealed record DevTokenRequest(int TenantNo, int BranchNo, int UserNo, int Minutes, IReadOnlyList<string> Permissions);

/// <summary>
/// Signs short-lived test tokens for the Development environment. Claim names, issuer and audience must
/// match the API (Registration.Api.DevAuth and ClaimsCurrentUser); a test signs here and validates there.
/// It refuses to run outside Development and never has a built-in key: the key comes from the caller.
/// </summary>
public static class DevTokenIssuer
{
    public const string Issuer = "registration-dev";
    public const string Audience = "registration-api";
    public const int MinimumKeyBytes = 32;
    public const int DefaultMinutes = 30;
    public const int MaxMinutes = 120;

    public static readonly IReadOnlyList<string> KnownPermissions = ["registration.create", "registration.duplicate-check"];

    public static string NewKey() => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(MinimumKeyBytes));

    public static string Issue(DevTokenRequest request, string? base64Key, string? environmentName, TimeProvider time)
    {
        if (!string.Equals(environmentName, "Development", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to issue a token: the environment is not Development.");

        if (request.TenantNo <= 0 || request.BranchNo <= 0 || request.UserNo <= 0)
            throw new ArgumentException("Tenant, branch and user numbers must be positive.");
        if (request.Minutes is < 1 or > MaxMinutes)
            throw new ArgumentException($"Minutes must be 1 to {MaxMinutes}.");
        var unknown = request.Permissions.Except(KnownPermissions).ToArray();
        if (unknown.Length > 0)
            throw new ArgumentException($"Unknown permission: {string.Join(", ", unknown)}.");

        if (string.IsNullOrWhiteSpace(base64Key))
            throw new InvalidOperationException("No signing key: set REGISTRATION_DEV_SIGNING_KEY (see the new-key command).");
        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(base64Key);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("The signing key must be base64.");
        }
        if (keyBytes.Length < MinimumKeyBytes)
            throw new InvalidOperationException($"The signing key must be at least {MinimumKeyBytes} bytes.");

        var now = time.GetUtcNow().UtcDateTime;
        var claims = new List<Claim>
        {
            new("tenant_no", request.TenantNo.ToString()),
            new("branch_no", request.BranchNo.ToString()),
            new("user_no", request.UserNo.ToString()),
        };
        claims.AddRange(request.Permissions.Select(p => new Claim("permission", p)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now,
            IssuedAt = now,
            Expires = now.AddMinutes(request.Minutes),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(keyBytes), SecurityAlgorithms.HmacSha256),
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
