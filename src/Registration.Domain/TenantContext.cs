namespace Registration.Domain;

/// <summary>
/// Who is registering and where. Always resolved on the server from the validated token;
/// never read from a request body. The legacy string forms (TNT/TNB/USR + number) are
/// derived inside pInsertRegistrationDetails from these numbers.
/// </summary>
public sealed record TenantContext(int TenantNo, int TenantBranchNo, int UserNo);
