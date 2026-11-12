namespace Registration.Application;

public enum ErrorKind
{
    Validation,
    Forbidden,
    Duplicate,
    IdempotencyKeyReuse,
    IdempotencyInProgress,
    PricingUnavailable,
    DependencyUnavailable,
    Unexpected,
}

/// <summary>Failure with a stable code. Messages must never contain patient data.</summary>
public sealed record Error(
    ErrorKind Kind,
    string Code,
    string Message,
    IReadOnlyDictionary<string, string[]>? Fields = null);

public sealed class Result<T>
{
    private Result(T? value, Error? error)
    {
        Value = value;
        Error = error;
    }

    public T? Value { get; }
    public Error? Error { get; }
    public bool IsSuccess => Error is null;

    public static Result<T> Ok(T value) => new(value, null);
    public static Result<T> Fail(Error error) => new(default, error);
}
