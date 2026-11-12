using System.Data;
using Microsoft.Data.SqlClient;
using Registration.Application;
using Registration.Domain;

namespace Registration.Infrastructure;

/// <summary>
/// Wraps pGetURNIDValidation_101, a read-only procedure that returns 0-4 (docs/api-contract.md).
/// Lab ID and ABHA checks are not wrapped yet (their procedure bodies are unread).
/// UNVERIFIED against a running database.
/// </summary>
public sealed class SqlDuplicateChecker(ISqlConnectionSource source, SqlOptions options) : IDuplicateChecker
{
    public async Task<DuplicateOutcome> CheckAsync(
        TenantContext context, string identifierType, string identifierValue, long? existingSubjectNo, CancellationToken ct)
    {
        await using var lease = await source.OpenAsync(ct);
        await using var command = lease.CreateCommand(options.CommandTimeoutSeconds);
        command.CommandType = CommandType.StoredProcedure;
        command.CommandText = "pGetURNIDValidation_101";
        command.Parameters.Add(new SqlParameter("@URNIDType", SqlDbType.VarChar, 50) { Value = identifierType });
        command.Parameters.Add(new SqlParameter("@URNID", SqlDbType.VarChar, 50) { Value = identifierValue });
        command.Parameters.Add(new SqlParameter("@TenantBranchID", SqlDbType.VarChar, 30) { Value = LegacyIds.Branch(context) });
        command.Parameters.Add(new SqlParameter("@TenantID", SqlDbType.VarChar, 30) { Value = LegacyIds.Tenant(context) });
        // The procedure declares SubjectNo as int; reject values it cannot hold instead of truncating.
        command.Parameters.Add(new SqlParameter("@SubjectNo", SqlDbType.Int)
        {
            Value = checked((int)(existingSubjectNo ?? 0)),
        });

        var scalar = await command.ExecuteScalarAsync(ct);
        var outcome = Convert.ToInt32(scalar);
        return Enum.IsDefined(typeof(DuplicateOutcome), outcome)
            ? (DuplicateOutcome)outcome
            : throw new InvalidOperationException($"Unexpected duplicate-check result {outcome}.");
    }
}
