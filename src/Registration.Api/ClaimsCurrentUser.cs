using System.Security.Claims;
using Registration.Application;
using Registration.Domain;

namespace Registration.Api;

/// <summary>
/// Reads tenant, branch, user and permissions from the validated token only. Claim names are
/// proposed (the token design is not decided); a missing or malformed claim means no context.
/// </summary>
public sealed class ClaimsCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public const string TenantClaim = "tenant_no";
    public const string BranchClaim = "branch_no";
    public const string UserClaim = "user_no";
    public const string PermissionClaim = "permission";

    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public TenantContext? Context
    {
        get
        {
            var p = Principal;
            if (p?.Identity?.IsAuthenticated != true) return null;
            if (!TryPositive(p, TenantClaim, out var tenant)) return null;
            if (!TryPositive(p, BranchClaim, out var branch)) return null;
            if (!TryPositive(p, UserClaim, out var userNo)) return null;
            return new TenantContext(tenant, branch, userNo);
        }
    }

    public bool HasPermission(string permission) =>
        Principal?.Claims.Any(c => c.Type == PermissionClaim && c.Value == permission) == true;

    private static bool TryPositive(ClaimsPrincipal p, string type, out int value)
    {
        value = 0;
        var raw = p.FindFirst(type)?.Value;
        return int.TryParse(raw, out value) && value > 0;
    }
}
