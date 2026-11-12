using System.Data;
using Microsoft.Data.SqlClient;
using Registration.Application;
using Registration.Domain;

namespace Registration.Infrastructure;

/// <summary>
/// Wraps pGetServicesAutoComplete (read-only). The procedure treats the search text as a LIKE prefix and
/// honours tenant config (WildCardSearch, ISSeperateBranchMaster). UNVERIFIED against a running database.
/// </summary>
public sealed class SqlServiceCatalog(ISqlConnectionSource source, SqlOptions options) : IServiceCatalog
{
    public async Task<IReadOnlyList<ServiceSearchItem>> SearchAsync(TenantContext context, string text, CancellationToken ct)
    {
        await using var lease = await source.OpenAsync(ct);
        await using var command = lease.CreateCommand(options.CommandTimeoutSeconds);
        command.CommandType = CommandType.StoredProcedure;
        command.CommandText = "pGetServicesAutoComplete";
        command.Parameters.Add(new SqlParameter("@SearchText", SqlDbType.NVarChar, 80) { Value = text });
        command.Parameters.Add(new SqlParameter("@TenantNo", SqlDbType.Int) { Value = context.TenantNo });
        command.Parameters.Add(new SqlParameter("@TenantBranchNo", SqlDbType.Int) { Value = context.TenantBranchNo });

        var items = new List<ServiceSearchItem>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new ServiceSearchItem(
                ServiceType: Text(reader, "ServiceType") ?? "",
                ServiceNo: Convert.ToInt32(reader.GetValue(reader.GetOrdinal("ServiceNo"))),
                ServiceCode: Text(reader, "ServiceCode") ?? "",
                ServiceName: Text(reader, "ServiceName") ?? "",
                DisplayText: Text(reader, "ServiceDisplayText"),
                CptCode: Text(reader, "CPTCode")));
            if (items.Count >= 30) break; // the legacy screen shows at most 30 matches
        }
        return items;
    }

    private static string? Text(SqlDataReader reader, string column)
    {
        var i = reader.GetOrdinal(column);
        return reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i));
    }
}
