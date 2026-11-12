namespace Registration.Infrastructure;

/// <summary>Redis connection settings come from configuration (environment or secret store), never source.</summary>
public static class RedisOptions
{
    public const string SectionName = "ConnectionStrings:Redis";
}
