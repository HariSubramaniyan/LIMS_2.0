namespace Registration.Infrastructure;

/// <summary>
/// The connection string comes from configuration at runtime (environment or secret store) and is never
/// stored in source or logged.
/// </summary>
public sealed class SqlOptions
{
    public const string SectionName = "ConnectionStrings:Registration";

    public required string ConnectionString { get; init; }
    public int CommandTimeoutSeconds { get; init; } = 30;
}
