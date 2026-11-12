using System.Collections.Concurrent;
using System.Data;
using Microsoft.Data.SqlClient;
using Registration.Application;
using Registration.Domain;
using Registration.Infrastructure;

/// <summary>
/// Concurrency measurements (docs/concurrency-plan.md). COMMITS synthetic data into the seeded SYNDEV tenant
/// of the local LIMS database, so it refuses to run unless: the database is LIMS on a LocalDB server, the
/// SYNDEV tenant exists, Subject is empty, and --commit-synthetic-data is passed. Remove the rows afterwards
/// with sql/cleanup-dev.sql. Results are measurements: a FINDING line is evidence of a race, not a harness
/// failure. Nothing is retried silently; errors and deadlocks are counted.
/// </summary>
internal static class ConcurrencyTrial
{
    private const int Workers = 16;
    private const int CallsPerWorker = 20;
    private const int ParallelRegistrations = 24;
    private const int RaceRequests = 12;
    private static readonly string[] PatternTypes = ["PAT", "VST", "TK", "BLL", "BLLCRECLI", "LINV", "BAR", "PRN"];

    public static async Task<int> RunAsync(string[] args, string connectionString)
    {
        if (!args.Contains("--commit-synthetic-data"))
        {
            Console.Error.WriteLine("This mode commits synthetic rows. Pass --commit-synthetic-data to confirm.");
            return 5;
        }

        await using var admin = new SqlConnection(connectionString);
        await admin.OpenAsync();

        var serverName = await Scalar<string>(admin, "SELECT @@SERVERNAME");
        var dbName = await Scalar<string>(admin, "SELECT DB_NAME()");
        if (dbName != "LIMS" || !serverName.Contains("LOCALDB", StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("Refusing to run: not the local LIMS database.");
            return 3;
        }
        if (await Scalar<int>(admin, "SELECT COUNT(*) FROM TenantList WHERE TenantListCODE = N'SYNDEV'") != 1)
        {
            Console.Error.WriteLine("Refusing to run: exactly one SYNDEV tenant must exist (run sql/seed-dev.sql).");
            return 6;
        }
        if (await Scalar<int>(admin, "SELECT COUNT(*) FROM Subject") != 0)
        {
            Console.Error.WriteLine("Refusing to run: Subject already contains rows.");
            return 4;
        }
        Console.WriteLine($"guards passed: {serverName} / {dbName}");

        var tenant = await Scalar<int>(admin, "SELECT TenantListNo FROM TenantList WHERE TenantListCODE = N'SYNDEV'");
        var branch = await Scalar<int>(admin, $"SELECT MIN(TenantBranchesNo) FROM TenantBranches WHERE TenantNo = {tenant}");
        var user = await Scalar<int>(admin, $"SELECT MIN(UsersNo) FROM Users WHERE TenantNo = {tenant}");
        var analyte = await Scalar<int>(admin, $"SELECT MIN(AnalyteNo) FROM Analyte WHERE TenantNo = {tenant}");
        var context = new TenantContext(tenant, branch, user);
        Console.WriteLine($"synthetic tenant={tenant} branch={branch} user={user} service={analyte}");

        var findings = 0;
        findings += await IdGenerators(connectionString, admin, tenant, branch);
        findings += await Registrations(connectionString, admin, context, analyte);
        Console.WriteLine(findings == 0
            ? "RESULT: no race evidence in these runs (not a proof of safety)"
            : $"RESULT: {findings} FINDING(s): race evidence, see lines above");
        Console.WriteLine("Synthetic rows were committed. Run sql/cleanup-dev.sql (dry run first) to remove them.");
        return 0;
    }

    // ---- A. pPatternIDGenerated called directly, in parallel, autocommit, as production uses it ----------
    private static async Task<int> IdGenerators(string connectionString, SqlConnection admin, int tenant, int branch)
    {
        var tid = "TNT" + tenant;
        var bid = "TNB" + branch;
        Console.WriteLine($"\n== A. ID generators: {Workers} workers x {CallsPerWorker} calls per type, own connection each call");

        foreach (var type in new[] { "BLLCRECLI", "LINV", "BAR", "PRN" })
        {
            if (await Scalar<int>(admin, $"SELECT COUNT(*) FROM PatternIDGenerate WHERE PatternType = N'{type}' AND TenantID = '{tid}'") == 0)
            {
                await using var insert = admin.CreateCommand();
                insert.CommandText =
                    "INSERT INTO PatternIDGenerate (Preffix, Separator, Suffix, Increament_By, IncrVal, PatternType, TenantID, TenantBranchID, PatternLength, IsVisitdateprefix, IsReset, Createdon, Modifiedon) " +
                    "VALUES (@p, N'-', 0, 1, 0, @t, @tid, @bid, 6, 0, 0, GETDATE(), GETDATE())";
                insert.Parameters.AddWithValue("@p", "C" + type[0]);
                insert.Parameters.AddWithValue("@t", type);
                insert.Parameters.AddWithValue("@tid", tid);
                insert.Parameters.AddWithValue("@bid", bid);
                await insert.ExecuteNonQueryAsync();
            }
        }

        var findings = 0;
        Console.WriteLine("type       | calls | nulls | duplicates | errors (deadlocks) | counter moved | expected");
        foreach (var type in PatternTypes)
        {
            var start = await Counter(admin, type, tid, bid);
            var ids = new ConcurrentBag<string?>();
            var errors = new ConcurrentBag<int>();
            await RunParallel(Workers, async _ =>
            {
                for (var i = 0; i < CallsPerWorker; i++)
                {
                    try
                    {
                        await using var c = new SqlConnection(connectionString);
                        await c.OpenAsync();
                        await using var cmd = c.CreateCommand();
                        cmd.CommandType = CommandType.StoredProcedure;
                        cmd.CommandText = "pPatternIDGenerated";
                        cmd.Parameters.Add(new SqlParameter("@PatternType", SqlDbType.NVarChar, 30) { Value = type });
                        cmd.Parameters.Add(new SqlParameter("@TenantID", SqlDbType.NVarChar, 15) { Value = tid });
                        cmd.Parameters.Add(new SqlParameter("@TenantBranchID", SqlDbType.NVarChar, 15) { Value = bid });
                        var output = new SqlParameter("@PatternID", SqlDbType.NVarChar, 35) { Direction = ParameterDirection.Output };
                        cmd.Parameters.Add(output);
                        await cmd.ExecuteNonQueryAsync();
                        ids.Add(output.Value is DBNull ? null : (string?)output.Value);
                    }
                    catch (SqlException ex)
                    {
                        errors.Add(ex.Number);
                    }
                }
            });

            var calls = Workers * CallsPerWorker;
            var nulls = ids.Count(x => x is null);
            var nonNull = ids.Where(x => x is not null).ToList();
            var duplicates = nonNull.Count - nonNull.Distinct().Count();
            var end = await Counter(admin, type, tid, bid);
            var moved = end - start;
            var expected = calls - errors.Count;
            var deadlocks = errors.Count(n => n == 1205);
            var bad = nulls > 0 || duplicates > 0 || errors.Count > 0 || moved != expected;
            if (bad) findings++;
            Console.WriteLine(
                $"{type,-10} | {calls,5} | {nulls,5} | {duplicates,10} | {errors.Count,6} ({deadlocks,3})     | {moved,13} | {expected,8}{(bad ? "  FINDING" : "")}");
        }
        return findings;
    }

    // ---- B, C, D. registrations through the real adapters and handler -------------------------------------
    private static async Task<int> Registrations(string connectionString, SqlConnection admin, TenantContext context, int analyte)
    {
        var options = new SqlOptions { ConnectionString = connectionString };
        var source = new SqlConnectionSource(options);
        var keyValue = new InMemoryIdempotencyKeyValue(TimeProvider.System);
        var idempotency = new KeyValueIdempotencyStore(keyValue);
        var events = new CountingEvents();
        RegisterPatientHandler NewHandler() => new(
            new Trial(context), new SqlPricingService(source, options), new SqlDuplicateChecker(source, options),
            new SqlRegistrationStore(source, options), idempotency, events, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RegisterPatientHandler>.Instance);

        var priced = await new SqlPricingService(source, options).PriceAsync(
            context, new PricingRequest([new ServiceLineDto(analyte, "ANA", 1, false)], null, null, null, null), default);
        if (!priced.IsSuccess)
        {
            Console.WriteLine($"pricing failed: {priced.Error?.Code}");
            return 1;
        }
        var net = priced.Value!.Net;

        RegisterPatientRequest Request(string identifier, string first) => new(
            new PatientDto(null, "Mr", first, null, "Concurrent", "Male", new DateOnly(1990, 1, 1), null, null, "5550100", null,
                [new IdentifierDto("SYN", identifier)], null, null),
            new VisitDto(null, null, null, null, null, null, null, null),
            [new ServiceLineDto(analyte, "ANA", 1, false)],
            new PaymentDto("Cash", net, null), null);

        var findings = 0;

        // B. different patients in parallel
        Console.WriteLine($"\n== B. {ParallelRegistrations} parallel registrations of different patients");
        var b = await RunMany(ParallelRegistrations, i => NewHandler().HandleAsync(Request($"SYN-CONC-B-{i:000}", $"B{i:000}"), $"b-{i}", default));
        var okB = b.Where(r => r.IsSuccess).Select(r => r.Value!).ToList();
        var rowsB = await Scalar<int>(admin, "SELECT COUNT(*) FROM Subject WHERE URNID LIKE 'SYN-CONC-B-%'");
        var bad = false;
        Console.WriteLine($"succeeded {okB.Count}/{ParallelRegistrations}; failures: {Summary(b.Where(r => !r.IsSuccess).Select(r => r.Error!.Code))}");
        Console.WriteLine($"distinct patient IDs {okB.Select(r => r.SubjectId).Distinct().Count()}, visit IDs {okB.Select(r => r.EncounterId).Distinct().Count()}, bill numbers {okB.Select(r => r.BillNo).Distinct().Count()}; Subject rows in database {rowsB}");
        if (okB.Count != ParallelRegistrations || okB.Select(r => r.SubjectId).Distinct().Count() != okB.Count ||
            okB.Select(r => r.EncounterId).Distinct().Count() != okB.Count || okB.Select(r => r.BillNo).Distinct().Count() != okB.Count ||
            rowsB != okB.Count) bad = true;
        if (bad) { findings++; Console.WriteLine("FINDING (B)"); }

        // C. same patient, different idempotency keys: the duplicate race
        Console.WriteLine($"\n== C. {RaceRequests} simultaneous requests for the SAME new patient (different keys)");
        var c = await RunMany(RaceRequests, i => NewHandler().HandleAsync(Request("SYN-CONC-C-SAME", "Same"), $"c-{i}", default));
        var okC = c.Count(r => r.IsSuccess);
        var rowsC = await Scalar<int>(admin, "SELECT COUNT(*) FROM Subject WHERE URNID = 'SYN-CONC-C-SAME'");
        Console.WriteLine($"succeeded {okC}; refused {c.Count(r => !r.IsSuccess)} ({Summary(c.Where(r => !r.IsSuccess).Select(r => r.Error!.Code))}); patient rows with that ID in database: {rowsC}");
        if (rowsC > 1 || okC > 1)
        {
            findings++;
            Console.WriteLine("FINDING (C): the same patient was registered more than once; the duplicate check is not safe under concurrency");
        }

        // D. same idempotency key and body
        Console.WriteLine($"\n== D. {RaceRequests} simultaneous requests with the SAME idempotency key and body");
        var d = await RunMany(RaceRequests, _ => NewHandler().HandleAsync(Request("SYN-CONC-D-ONE", "One"), "d-same-key", default));
        var okD = d.Where(r => r.IsSuccess).Select(r => r.Value!).ToList();
        var rowsD = await Scalar<int>(admin, "SELECT COUNT(*) FROM Subject WHERE URNID = 'SYN-CONC-D-ONE'");
        Console.WriteLine($"answered ok {okD.Count} (distinct bills {okD.Select(r => r.BillNo).Distinct().Count()}); other: {Summary(d.Where(r => !r.IsSuccess).Select(r => r.Error!.Code))}; patient rows in database: {rowsD}");
        if (rowsD != 1 || okD.Select(r => r.BillNo).Distinct().Count() > 1)
        {
            findings++;
            Console.WriteLine("FINDING (D): the same idempotency key produced more than one registration");
        }

        Console.WriteLine($"\ncompleted events published: {events.Count} (expected {okB.Count + okC + 1})");
        return findings;
    }

    private static string Summary(IEnumerable<string> items) =>
        string.Join(", ", items.GroupBy(x => x).Select(g => $"{g.Key} x{g.Count()}")) is { Length: > 0 } s ? s : "none";

    // Starts all tasks together so they really overlap.
    private static async Task RunParallel(int count, Func<int, Task> work)
    {
        var gate = new TaskCompletionSource();
        var tasks = Enumerable.Range(0, count).Select(i => Task.Run(async () => { await gate.Task; await work(i); })).ToArray();
        await Task.Delay(200);
        gate.SetResult();
        await Task.WhenAll(tasks);
    }

    private static async Task<List<Result<RegistrationResponse>>> RunMany(int count, Func<int, Task<Result<RegistrationResponse>>> work)
    {
        var gate = new TaskCompletionSource();
        var tasks = Enumerable.Range(0, count).Select(i => Task.Run(async () =>
        {
            await gate.Task;
            try
            {
                return await work(i);
            }
            catch (Exception ex)
            {
                return Result<RegistrationResponse>.Fail(new Error(ErrorKind.Unexpected, "exception:" + ex.GetType().Name, ex.Message));
            }
        })).ToArray();
        await Task.Delay(200);
        gate.SetResult();
        return [.. await Task.WhenAll(tasks)];
    }

    private static async Task<long> Counter(SqlConnection c, string type, string tid, string bid) =>
        await Scalar<long>(c, $"SELECT IncrVal FROM PatternIDGenerate WHERE PatternType = N'{type}' AND TenantID = '{tid}' AND TenantBranchID = '{bid}'");

    private static async Task<T> Scalar<T>(SqlConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return (T)Convert.ChangeType((await cmd.ExecuteScalarAsync())!, typeof(T));
    }

    private sealed class Trial(TenantContext context) : ICurrentUser
    {
        public TenantContext? Context { get; } = context;
        public bool HasPermission(string permission) => permission == Permissions.Create;
    }

    private sealed class CountingEvents : IEventPublisher
    {
        private int count;
        public int Count => count;
        public Task PublishAsync(RegistrationCompleted evt, CancellationToken ct)
        {
            Interlocked.Increment(ref count);
            return Task.CompletedTask;
        }
    }
}
