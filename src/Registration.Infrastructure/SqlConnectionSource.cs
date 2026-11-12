using Microsoft.Data.SqlClient;

namespace Registration.Infrastructure;

/// <summary>
/// An open connection for one adapter call. Normally the adapter owns a fresh connection. A trial harness
/// can instead supply a connection with an outer transaction it will roll back; the adapter then runs its
/// commands in that transaction and must not commit or roll it back.
/// </summary>
public sealed class SqlLease(SqlConnection connection, SqlTransaction? externalTransaction, bool ownsConnection)
    : IAsyncDisposable
{
    public SqlConnection Connection { get; } = connection;

    /// <summary>Transaction owned by the caller, or null when the adapter manages its own.</summary>
    public SqlTransaction? ExternalTransaction { get; } = externalTransaction;

    public SqlCommand CreateCommand(int timeoutSeconds)
    {
        var command = Connection.CreateCommand();
        command.CommandTimeout = timeoutSeconds;
        if (ExternalTransaction is not null) command.Transaction = ExternalTransaction;
        return command;
    }

    public ValueTask DisposeAsync() => ownsConnection ? Connection.DisposeAsync() : ValueTask.CompletedTask;
}

public interface ISqlConnectionSource
{
    Task<SqlLease> OpenAsync(CancellationToken ct);
}

/// <summary>Production source: a new pooled connection per call.</summary>
public sealed class SqlConnectionSource(SqlOptions options) : ISqlConnectionSource
{
    public async Task<SqlLease> OpenAsync(CancellationToken ct)
    {
        var connection = new SqlConnection(options.ConnectionString);
        try
        {
            await connection.OpenAsync(ct);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
        return new SqlLease(connection, externalTransaction: null, ownsConnection: true);
    }
}

/// <summary>Trial source: every call shares one connection and an outer transaction the caller controls.</summary>
public sealed class SharedTransactionSource(SqlConnection connection, SqlTransaction transaction) : ISqlConnectionSource
{
    public Task<SqlLease> OpenAsync(CancellationToken ct) =>
        Task.FromResult(new SqlLease(connection, transaction, ownsConnection: false));
}
