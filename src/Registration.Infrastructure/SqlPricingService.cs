using System.Data;
using Microsoft.Data.SqlClient;
using Registration.Application;
using Registration.Domain;

namespace Registration.Infrastructure;

/// <summary>
/// Resolves rates by calling pGetRegistrationServiceDetails (read-only) once per service, for the Cash
/// payment type, with tenant and branch from the token. Price list selection happens inside the procedure
/// (docs/registration-contract.md, pricing section). UNVERIFIED against a running database, including
/// passing a null ServiceID (the legacy UI passes the ID returned by the service search).
/// </summary>
public sealed class SqlPricingService(ISqlConnectionSource source, SqlOptions options) : IPricingService
{
    public async Task<Result<PricedOrder>> PriceAsync(TenantContext context, PricingRequest request, CancellationToken ct)
    {
        await using var lease = await source.OpenAsync(ct);

        var lines = new List<PricedLine>(request.Services.Count);
        var missing = new Dictionary<string, string[]>();
        for (var i = 0; i < request.Services.Count; i++)
        {
            var service = request.Services[i];
            var line = await PriceOneAsync(lease, context, request, service, ct);
            if (line is null) missing[$"services[{i}]"] = ["service is inactive or has no price for this branch"];
            else lines.Add(line);
        }

        if (missing.Count > 0)
            return Result<PricedOrder>.Fail(new Error(
                ErrorKind.Validation, "service-unavailable", "One or more services cannot be priced.", missing));

        return Result<PricedOrder>.Ok(PriceCalculator.Totals(lines));
    }

    private async Task<PricedLine?> PriceOneAsync(
        SqlLease lease, TenantContext context, PricingRequest request, ServiceLineDto service, CancellationToken ct)
    {
        await using var command = lease.CreateCommand(options.CommandTimeoutSeconds);
        command.CommandType = CommandType.StoredProcedure;
        command.CommandText = "pGetRegistrationServiceDetails";
        Add(command, "@RefferralType", SqlDbType.VarChar, 15, request.ReferralType);
        Add(command, "@ServiceType", SqlDbType.VarChar, 15, service.ServiceType);
        Add(command, "@PaymentType", SqlDbType.VarChar, 15, "Cash");
        Add(command, "@CustomerNo", SqlDbType.Int, 0, request.CustomerNo);
        Add(command, "@DoctorNo", SqlDbType.Int, 0, request.DoctorNo);
        Add(command, "@ServiceNo", SqlDbType.Int, 0, service.ServiceNo);
        Add(command, "@TenantNo", SqlDbType.Int, 0, context.TenantNo);
        Add(command, "@TenantBranchNo", SqlDbType.Int, 0, context.TenantBranchNo);
        // The legacy UI sends 'PL' + number when a price list is chosen.
        Add(command, "@PriceId", SqlDbType.VarChar, 15, request.PriceListNo is { } pl ? "PL" + pl : null);
        Add(command, "@PriceNo", SqlDbType.Int, 0, request.PriceListNo);

        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;

        var rate = Decimal(reader, "ServiceAmount");
        var info = new ServiceCatalogInfo(
            ServiceId: Text(reader, "ServiceID") ?? throw Missing("ServiceID"),
            ServiceCode: Text(reader, "ServiceCode") ?? throw Missing("ServiceCode"),
            ServiceName: Text(reader, "ServiceName") ?? throw Missing("ServiceName"),
            DepartmentNo: Int(reader, "DepartmentNo"),
            DepartmentName: Text(reader, "DepartmentName"),
            PriceListNo: Int(reader, "PriceListNo"),
            IsDiscountable: Bool(reader, "IsDiscountable"),
            IsFreeService: Bool(reader, "IsFreeService"),
            IsQuantityChange: Bool(reader, "IsQuantityChange"),
            IsAmountEditable: Bool(reader, "IsAmountEditable"),
            IsOutsource: Bool(reader, "IsOutsource"),
            HasComponents: Bool(reader, "HasComponents"),
            IsAllowZeroBilling: Bool(reader, "IsallowzeroBilling"),
            IsMaternalInfo: Bool(reader, "IsMaternalInfo"),
            IsNewBornScreening: Bool(reader, "IsNewBornScreening"),
            CptCode: Text(reader, "CPTCode"),
            LoincCode: Text(reader, "LoincCode"),
            NonOrderableGroups: Text(reader, "NonOrderableGroups"),
            GroupContainingAnalytes: Text(reader, "GroupContainingAnalytes"),
            AnalyteExistsInGroups: Text(reader, "AnalyteExistsInGroups"));

        return new PricedLine(
            service.ServiceNo, service.ServiceType, service.Quantity, rate, rate * service.Quantity,
            Decimal(reader, "Discount"), Text(reader, "DiscountType") ?? "A", Decimal(reader, "Net"), info);
    }

    private static void Add(SqlCommand command, string name, SqlDbType type, int size, object? value)
    {
        var parameter = size > 0 ? new SqlParameter(name, type, size) : new SqlParameter(name, type);
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    private static InvalidOperationException Missing(string column) =>
        new($"pGetRegistrationServiceDetails did not return the expected column '{column}'.");

    private static int Ordinal(SqlDataReader reader, string column)
    {
        try { return reader.GetOrdinal(column); }
        catch (IndexOutOfRangeException) { throw Missing(column); }
    }

    private static string? Text(SqlDataReader reader, string column)
    {
        var i = Ordinal(reader, column);
        return reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i));
    }

    private static decimal Decimal(SqlDataReader reader, string column)
    {
        var i = Ordinal(reader, column);
        return reader.IsDBNull(i) ? 0m : Convert.ToDecimal(reader.GetValue(i));
    }

    private static int Int(SqlDataReader reader, string column)
    {
        var i = Ordinal(reader, column);
        return reader.IsDBNull(i) ? 0 : Convert.ToInt32(reader.GetValue(i));
    }

    private static bool Bool(SqlDataReader reader, string column)
    {
        var i = Ordinal(reader, column);
        return !reader.IsDBNull(i) && Convert.ToBoolean(reader.GetValue(i));
    }
}
