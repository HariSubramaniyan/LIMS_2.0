namespace Registration.Api;

public enum IdempotencyBackend
{
    Redis,
    InMemory,
}

public static class IdempotencyBackendSetting
{
    public const string SectionName = "Idempotency:Backend";

    /// <summary>
    /// Redis is the default and the only production backend. InMemory is a development stand-in for when no
    /// Redis server exists; selecting it outside Development stops startup. Unknown values stop startup too.
    /// </summary>
    public static IdempotencyBackend Resolve(string? configured, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(configured) || string.Equals(configured, "Redis", StringComparison.OrdinalIgnoreCase))
            return IdempotencyBackend.Redis;
        if (string.Equals(configured, "InMemory", StringComparison.OrdinalIgnoreCase))
        {
            if (!isDevelopment)
                throw new InvalidOperationException($"{SectionName}=InMemory is only allowed in the Development environment.");
            return IdempotencyBackend.InMemory;
        }
        throw new InvalidOperationException($"{SectionName} must be Redis or InMemory.");
    }
}
