using Registration.Domain;

namespace Registration.Infrastructure;

/// <summary>
/// The legacy procedures use string forms of the numeric keys: "TNT"+tenant, "TNB"+branch. The same
/// derivation happens inside pInsertRegistrationDetails (lines 28-30) and pGetURNIDValidation_101.
/// </summary>
internal static class LegacyIds
{
    public static string Tenant(TenantContext context) => "TNT" + context.TenantNo;
    public static string Branch(TenantContext context) => "TNB" + context.TenantBranchNo;
}
