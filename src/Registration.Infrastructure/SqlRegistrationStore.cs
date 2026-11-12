using System.Data;
using Microsoft.Data.SqlClient;
using Registration.Application;
using Registration.Domain;

namespace Registration.Infrastructure;

/// <summary>
/// Calls pInsertRegistrationDetails inside ONE transaction so subject, order and bill commit together or
/// not at all. The legacy procedures contain no transaction of their own. UNVERIFIED against a running
/// database beyond one rollback-only trial (docs/seed-plan.md run log): the result set holds BillNo,
/// PrimaryID, PrimaryEncounterID and SubjectEncounterNo, which the store requires; it rolls back (by
/// throwing) when any is missing. Barcode generation is a separate legacy
/// step that is not implemented here, so the status is reported as NotRequested.
/// </summary>
public sealed class SqlRegistrationStore(ISqlConnectionSource source, SqlOptions options) : IRegistrationStore
{
    public async Task<StoredRegistration> RegisterAsync(
        TenantContext context, RegisterPatientRequest request, PricedOrder pricing, CancellationToken ct)
    {
        var subjectEntity = RegistrationJsonBuilder.SubjectEntity(request);
        var billingEntity = RegistrationJsonBuilder.BillingEntity(request, pricing);

        await using var lease = await source.OpenAsync(ct);
        // Own the transaction unless the caller (a trial harness) supplied one and will roll it back.
        var ownsTransaction = lease.ExternalTransaction is null;
        SqlTransaction? ownTransaction = null;
        if (ownsTransaction) ownTransaction = (SqlTransaction)await lease.Connection.BeginTransactionAsync(ct);
        try
        {
            await using var command = lease.CreateCommand(options.CommandTimeoutSeconds);
            if (ownTransaction is not null) command.Transaction = ownTransaction;
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = "pInsertRegistrationDetails";
            // Numeric keys only: the procedure derives the TNT/TNB/USR strings itself.
            command.Parameters.Add(new SqlParameter("@TenantNo", SqlDbType.Int) { Value = context.TenantNo });
            command.Parameters.Add(new SqlParameter("@TenantBranchNo", SqlDbType.Int) { Value = context.TenantBranchNo });
            command.Parameters.Add(new SqlParameter("@UserNo", SqlDbType.Int) { Value = context.UserNo });
            command.Parameters.Add(new SqlParameter("@SubjectEntity", SqlDbType.NVarChar, -1) { Value = subjectEntity });
            command.Parameters.Add(new SqlParameter("@BillingEntity", SqlDbType.NVarChar, -1) { Value = billingEntity });
            // Flag and SubjectBillNumber stay null: a normal new registration (values are undocumented).

            StoredRegistration? stored = null;
            await using (var reader = await command.ExecuteReaderAsync(ct))
            {
                do
                {
                    if (stored is null && HasColumns(reader) && await reader.ReadAsync(ct))
                        stored = Map(reader, request, pricing);
                }
                while (await reader.NextResultAsync(ct));
            }

            if (stored is null)
                throw new InvalidOperationException("pInsertRegistrationDetails returned no registration result.");

            if (ownTransaction is not null) await ownTransaction.CommitAsync(ct);
            return stored;
        }
        catch
        {
            if (ownTransaction is not null) await ownTransaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            if (ownTransaction is not null) await ownTransaction.DisposeAsync();
        }
    }

    // Column names confirmed in the rollback trial. PrimaryID is the patient's display ID (PAT pattern) and
    // PrimaryEncounterID the visit display ID (VST pattern); SubjectID/SubjectEncounterID are internal
    // identity-derived IDs. The result set also carries a generated patient-portal Password column, which
    // must never be read, returned or logged.
    private static readonly string[] Required = ["BillNo", "PrimaryID", "PrimaryEncounterID", "SubjectEncounterNo"];

    private static bool HasColumns(SqlDataReader reader)
    {
        var names = Enumerable.Range(0, reader.FieldCount)
            .Select(reader.GetName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Required.All(names.Contains);
    }

    private static StoredRegistration Map(SqlDataReader reader, RegisterPatientRequest request, PricedOrder pricing)
    {
        string Text(string column) =>
            Convert.ToString(reader.GetValue(reader.GetOrdinal(column))) ?? throw new InvalidOperationException(column);

        var paid = request.Payment.Amount;
        return new StoredRegistration(
            SubjectEncounterNo: Convert.ToInt64(reader.GetValue(reader.GetOrdinal("SubjectEncounterNo"))),
            SubjectId: Text("PrimaryID"),
            EncounterId: Text("PrimaryEncounterID"),
            BillNo: Text("BillNo"),
            PaidAmount: paid,
            DueAmount: pricing.Net - paid,
            BarcodeStatus: "NotRequested");
    }
}
