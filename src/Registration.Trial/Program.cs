using Microsoft.Data.SqlClient;
using Registration.Application;
using Registration.Domain;
using Registration.Infrastructure;

// Adapter trial. Runs the real SQL adapters and the real handler against the local LIMS database inside
// ONE outer transaction that is ALWAYS rolled back. Synthetic data only. Refuses to run unless the database
// is LIMS on a LocalDB server and Subject is empty. The connection string is read from the
// LIMS_TRIAL_CONNECTION environment variable and is never printed.

var connectionString = Environment.GetEnvironmentVariable("LIMS_TRIAL_CONNECTION");
if (string.IsNullOrWhiteSpace(connectionString))
{
    Console.Error.WriteLine("LIMS_TRIAL_CONNECTION is not set.");
    return 2;
}

// "concurrency" mode COMMITS synthetic data and needs an explicit flag (see ConcurrencyTrial.cs).
if (args.Contains("concurrency"))
{
    return await ConcurrencyTrial.RunAsync(args, connectionString);
}

var failures = 0;
void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
    if (!ok) failures++;
}

await using var connection = new SqlConnection(connectionString);
await connection.OpenAsync();

async Task<T> Scalar<T>(string sql, SqlTransaction? tx = null)
{
    await using var c = connection.CreateCommand();
    c.CommandText = sql;
    c.Transaction = tx;
    return (T)Convert.ChangeType((await c.ExecuteScalarAsync())!, typeof(T));
}

var serverName = await Scalar<string>("SELECT @@SERVERNAME");
var dbName = await Scalar<string>("SELECT DB_NAME()");
if (!dbName.Equals("LIMS", StringComparison.Ordinal) || !serverName.Contains("LOCALDB", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Refusing to run: not the local LIMS database.");
    return 3;
}
if (await Scalar<int>("SELECT COUNT(*) FROM Subject") != 0)
{
    Console.Error.WriteLine("Refusing to run: Subject already contains rows.");
    return 4;
}
Console.WriteLine($"guards passed: {serverName} / {dbName}");

const string SeedSql = """
    SET QUOTED_IDENTIFIER ON;
    DECLARE @Today datetime = GETDATE();
    DECLARE @T int, @B int, @U int, @D int, @A int, @PL int;
    DECLARE @TID varchar(15), @BID varchar(15), @AnalyteID varchar(15), @PLID varchar(15);
    INSERT INTO TenantList (TenantListCODE, TenantListName, TenantDisplayText, Status, CreatedOn, CreatedBy)
    VALUES (N'SYN', N'Synthetic Tenant', N'Synthetic Tenant', 1, @Today, N'SEED');
    SET @T = SCOPE_IDENTITY(); SET @TID = 'TNT' + CAST(@T AS varchar(10));
    INSERT INTO TenantBranches (TenantBranchesCode, TenantBranchesName, BranchDisplayText, TimeZone, TenantID, Status, CreatedOn, CreatedBy, TenantNo, IsProcessing, IsLive)
    VALUES (N'SYNB', N'Synthetic Branch', N'Synthetic Branch', N'+05:30', @TID, 1, @Today, N'SEED', @T, 1, 1);
    SET @B = SCOPE_IDENTITY(); SET @BID = 'TNB' + CAST(@B AS varchar(10));
    INSERT INTO Users (UsersName, IsActive, TenantID, TenantBranchID, TenantNo, TenantBranchNo, Status, CreateOn, Createdby)
    VALUES (N'Synthetic User', 1, @TID, @BID, @T, @B, 1, @Today, N'SEED');
    SET @U = SCOPE_IDENTITY();
    INSERT INTO Department (DepartmentCode, DepartmentName, DeptDisplayText, TenantID, TenantBranchID, TenantNo, TenantBranchNo, Status, CreatedOn, CreatedBy)
    VALUES (N'SYNDEP', N'Synthetic Department', N'Synthetic Department', @TID, @BID, @T, @B, 1, @Today, N'SEED');
    SET @D = SCOPE_IDENTITY();
    INSERT INTO Analyte (AnalyteCODE, AnalyteName, AnalyteDisplayText, AnalyteDeptID, DepartmentNo, AnalyteISOrderable, IsActive, Status, Isdiscountable, IsQuantityChange, IsAmountEditable, IsCritical, ReleaseHours, TenantID, TenantBranchID, TenantNo, TenantBranchNo, CreatedOn, CreatedBy)
    SELECT N'SYNA1', N'Synthetic Analyte', N'Synthetic Analyte', DepartmentID, @D, 1, 1, 1, 1, 0, 0, 0, 0, @TID, @BID, @T, @B, @Today, N'SEED' FROM Department WHERE DepartmentNo = @D;
    SET @A = SCOPE_IDENTITY(); SELECT @AnalyteID = AnalyteID FROM Analyte WHERE AnalyteNo = @A;
    INSERT INTO PriceList (PriceListCode, PriceListName, IsDefaultPriceList, EffectiveFrom, EffectiveTo, TenantID, TenantBranchID, STATUS, CreatedOn, CreatedBy, TenantNo, TenantbranchNo, PricelistType)
    VALUES (N'SYNPL', N'Synthetic Price List', 1, DATEADD(year, -1, @Today), DATEADD(year, 1, @Today), @TID, @BID, 1, @Today, N'SEED', @T, @B, N'Blng');
    SET @PL = SCOPE_IDENTITY(); SELECT @PLID = PriceListID FROM PriceList WHERE PriceListNo = @PL;
    INSERT INTO PriceListServices (ServiceID, ServiceTypeCode, PriceListID, Amount, TenantID, TenantBranchID, STATUS, CreatedOn, CreatedBy, ServiceNo, TenantNo, TenantbranchNo, PriceListNo)
    VALUES (@AnalyteID, N'ANA', @PLID, 100.00, @TID, @BID, 1, @Today, N'SEED', @A, @T, @B, @PL);
    INSERT INTO PatternIDGenerate (Preffix, Separator, Suffix, Increament_By, IncrVal, PatternType, TenantID, TenantBranchID, PatternLength, IsVisitdateprefix, IsReset, Createdon, Modifiedon)
    VALUES (N'SP', N'-', 0, 1, 0, N'PAT', @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'SV', N'-', 0, 1, 0, N'VST', @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'ST', N'-', 0, 1, 0, N'TK',  @TID, @BID, 6, 0, 0, @Today, @Today),
           (N'SB', N'-', 0, 1, 0, N'BLL', @TID, @BID, 6, 0, 0, @Today, @Today);
    INSERT INTO CurrencyTenantMap (CurrencyID, IsDefaultCurrency, TenantID, TenantBranchID, STATUS, CreatedOn, CreatedBy)
    VALUES (N'INR', 1, @TID, @BID, 1, @Today, N'SEED');
    SELECT @T AS TenantNo, @B AS BranchNo, @U AS UserNo, @A AS AnalyteNo;
    """;

var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
try
{
    TenantContext context;
    int analyteNo;
    await using (var seed = connection.CreateCommand())
    {
        seed.Transaction = transaction;
        seed.CommandText = SeedSql;
        await using var r = await seed.ExecuteReaderAsync();
        await r.ReadAsync();
        context = new TenantContext(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2));
        analyteNo = r.GetInt32(3);
    }
    Console.WriteLine($"seeded tenant={context.TenantNo} branch={context.TenantBranchNo} user={context.UserNo} analyte={analyteNo}");

    var options = new SqlOptions { ConnectionString = "unused-in-trial" };
    var source = new SharedTransactionSource(connection, transaction);
    var duplicates = new SqlDuplicateChecker(source, options);
    var pricing = new SqlPricingService(source, options);
    var store = new SqlRegistrationStore(source, options);

    // 1. duplicate check on a new identifier
    var d0 = await duplicates.CheckAsync(context, "SYN", "SYN-TRIAL-0001", null, CancellationToken.None);
    Check("duplicate check: new identifier returns None", d0 == DuplicateOutcome.None, d0.ToString());

    // 2. pricing
    var serviceLine = new ServiceLineDto(analyteNo, "ANA", 1, false);
    var priced = await pricing.PriceAsync(
        context, new PricingRequest([serviceLine], null, null, null, null), CancellationToken.None);
    Check("pricing: succeeds for the seeded analyte", priced.IsSuccess, priced.Error?.Code ?? "");
    Check("pricing: rate 100, net 100, gross 100", priced.IsSuccess && priced.Value!.Gross == 100m && priced.Value.Net == 100m,
        priced.IsSuccess ? $"gross={priced.Value!.Gross} net={priced.Value.Net} discount={priced.Value.Discount}" : "");
    Check("pricing: catalog data carried", priced.IsSuccess && priced.Value!.Lines[0].Info.ServiceCode == "SYNA1");

    var unknown = await pricing.PriceAsync(
        context, new PricingRequest([new ServiceLineDto(analyteNo + 999, "ANA", 1, false)], null, null, null, null),
        CancellationToken.None);
    Check("pricing: unknown service is rejected, not priced",
        !unknown.IsSuccess && unknown.Error!.Code == "service-unavailable", unknown.Error?.Code ?? "");

    // 3. full handler with the real adapters; idempotency and events are in-memory doubles
    var user = new TrialUser(context);
    var idempotency = new TrialIdempotency();
    var events = new TrialEvents();
    var handler = new RegisterPatientHandler(user, pricing, duplicates, store, idempotency, events, TimeProvider.System,
        Microsoft.Extensions.Logging.Abstractions.NullLogger<RegisterPatientHandler>.Instance);
    var request = new RegisterPatientRequest(
        new PatientDto(null, "Mr", "Test", null, "Patient", "Male", new DateOnly(1990, 1, 1), null, null, "5550100", null,
            [new IdentifierDto("SYN", "SYN-TRIAL-0001")], null, null),
        new VisitDto("OP", null, null, null, null, null, null, null),
        [serviceLine],
        new PaymentDto("Cash", 100m, null),
        null);

    var first = await handler.HandleAsync(request, "trial-key-1", CancellationToken.None);
    Check("register: succeeds", first.IsSuccess, first.Error is null ? "" : $"{first.Error.Code}");
    if (first.IsSuccess)
    {
        var v = first.Value!;
        Check("register: patient display ID follows the PAT pattern", v.SubjectId == "SP000001", v.SubjectId);
        Check("register: visit display ID follows the VST pattern", v.EncounterId == "SV000001", v.EncounterId);
        Check("register: bill number follows the BLL pattern", v.BillNo == "SB000001", v.BillNo);
        Check("register: amounts net 100, paid 100, due 0", v.NetAmount == 100m && v.PaidAmount == 100m && v.DueAmount == 0m,
            $"net={v.NetAmount} paid={v.PaidAmount} due={v.DueAmount}");
        Check("register: encounter number returned", v.SubjectEncounterNo > 0, v.SubjectEncounterNo.ToString());
        Check("register: one event published", events.Count == 1, events.Count.ToString());
    }

    var rows = await Scalar<string>(
        "SELECT CONCAT(" +
        "(SELECT COUNT(*) FROM Subject), '/', (SELECT COUNT(*) FROM SubjectEncounter), '/', (SELECT COUNT(*) FROM SubjectBill), '/', " +
        "(SELECT COUNT(*) FROM Orders), '/', (SELECT COUNT(*) FROM Orderlist), '/', (SELECT COUNT(*) FROM BillPayments))", transaction);
    Check("register: wrote 1 subject, 1 encounter, 1 bill, 1 order, 1 order line, 1 payment", rows == "1/1/1/1/1/1", rows);

    // 4. replay returns the same result without another registration
    var replay = await handler.HandleAsync(request, "trial-key-1", CancellationToken.None);
    var subjectsAfterReplay = await Scalar<int>("SELECT COUNT(*) FROM Subject", transaction);
    Check("replay: same key and body returns the original result",
        replay.IsSuccess && first.IsSuccess && replay.Value == first.Value);
    Check("replay: no second subject written", subjectsAfterReplay == 1, subjectsAfterReplay.ToString());

    // 5. duplicate outcomes against the patient registered in this transaction
    var d1 = await duplicates.CheckAsync(context, "SYN", "SYN-TRIAL-0001", null, CancellationToken.None);
    Check("duplicate check: registered identifier returns SamePatientExists", d1 == DuplicateOutcome.SamePatientExists, d1.ToString());

    var registeredSubjectNo = await Scalar<long>("SELECT TOP 1 SubjectNo FROM Subject", transaction);
    var dSame = await duplicates.CheckAsync(context, "SYN", "SYN-TRIAL-0001", registeredSubjectNo, CancellationToken.None);
    Check("duplicate check: same patient excluded when its number is given", dSame == DuplicateOutcome.None, dSame.ToString());

    var second = await handler.HandleAsync(request, "trial-key-2", CancellationToken.None);
    Check("register again with the same identifier: conflict, nothing written",
        !second.IsSuccess && second.Error!.Kind == ErrorKind.Duplicate &&
        await Scalar<int>("SELECT COUNT(*) FROM Subject", transaction) == 1,
        second.Error?.Code ?? "succeeded");
}
catch (Exception ex)
{
    Check("trial ran without an unexpected exception", false, ex.GetType().Name + ": " + ex.Message);
}
finally
{
    await transaction.RollbackAsync();
    await transaction.DisposeAsync();
}

var leftovers = await Scalar<string>(
    "SELECT CONCAT((SELECT COUNT(*) FROM TenantList), '/', (SELECT COUNT(*) FROM Analyte), '/', (SELECT COUNT(*) FROM PriceList), '/', " +
    "(SELECT COUNT(*) FROM PatternIDGenerate), '/', (SELECT COUNT(*) FROM Subject), '/', (SELECT COUNT(*) FROM SubjectBill), '/', " +
    "(SELECT COUNT(*) FROM Orders), '/', (SELECT COUNT(*) FROM AuditTrial))");
Check("rolled back: every checked table is empty again", leftovers == "0/0/0/0/0/0/0/0", leftovers);

Console.WriteLine(failures == 0 ? "RESULT: all checks passed" : $"RESULT: {failures} check(s) failed");
return failures == 0 ? 0 : 1;

sealed class TrialUser(TenantContext context) : ICurrentUser
{
    public TenantContext? Context { get; } = context;
    public bool HasPermission(string permission) => permission == Permissions.Create;
}

sealed class TrialEvents : IEventPublisher
{
    public int Count { get; private set; }
    public Task PublishAsync(RegistrationCompleted evt, CancellationToken ct)
    {
        Count++;
        return Task.CompletedTask;
    }
}

sealed class TrialIdempotency : IIdempotencyStore
{
    private readonly Dictionary<string, (string Hash, RegistrationResponse? Response)> entries = [];

    public Task<IdempotencyBegin> BeginAsync(TenantContext context, string key, string requestHash, CancellationToken ct)
    {
        var scoped = $"{context.TenantNo}:{context.UserNo}:{key}";
        if (!entries.TryGetValue(scoped, out var existing))
        {
            entries[scoped] = (requestHash, null);
            return Task.FromResult(new IdempotencyBegin(IdempotencyBeginKind.Started));
        }
        if (existing.Hash != requestHash) return Task.FromResult(new IdempotencyBegin(IdempotencyBeginKind.KeyReuse));
        return Task.FromResult(existing.Response is null
            ? new IdempotencyBegin(IdempotencyBeginKind.InProgress)
            : new IdempotencyBegin(IdempotencyBeginKind.Replay, existing.Response));
    }

    public Task CompleteAsync(TenantContext context, string key, RegistrationResponse response, CancellationToken ct)
    {
        var scoped = $"{context.TenantNo}:{context.UserNo}:{key}";
        entries[scoped] = (entries[scoped].Hash, response);
        return Task.CompletedTask;
    }

    public Task AbortAsync(TenantContext context, string key, CancellationToken ct)
    {
        entries.Remove($"{context.TenantNo}:{context.UserNo}:{key}");
        return Task.CompletedTask;
    }
}
