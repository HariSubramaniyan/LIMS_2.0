using Microsoft.IdentityModel.Tokens;

namespace Registration.Api;

/// <summary>
/// Development-only token validation, used so the page can be tried before the real OAuth 2.0 login exists.
/// It is honoured only in the Development environment and only when a signing key is configured; in any
/// other environment a configured key stops startup. The key itself comes from configuration (environment
/// or secret store), never source.
/// </summary>
public static class DevAuth
{
    public const string Issuer = "registration-dev";
    public const string Audience = "registration-api";
    public const int MinimumKeyBytes = 32;

    /// <summary>Returns null when no development key is configured; throws when one is set outside Development.</summary>
    public static SymmetricSecurityKey? KeyFromConfiguration(string? configuredKey, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(configuredKey)) return null;
        if (!isDevelopment)
            throw new InvalidOperationException("Auth:DevSigningKey is only allowed in the Development environment.");
        return KeyFrom(configuredKey);
    }

    public static SymmetricSecurityKey KeyFrom(string base64)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("The development signing key must be base64.");
        }
        if (bytes.Length < MinimumKeyBytes)
            throw new InvalidOperationException($"The development signing key must be at least {MinimumKeyBytes} bytes.");
        return new SymmetricSecurityKey(bytes);
    }

    public static TokenValidationParameters Parameters(SymmetricSecurityKey key) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = key,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        RequireSignedTokens = true,
        RequireExpirationTime = true,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
    };
}
