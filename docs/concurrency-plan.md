# ID and duplicate concurrency test plan (plan approved; harness written and built, NOT run)

## Why
The legacy tables have no primary key, unique constraint or index on Subject, SubjectEncounter and SubjectBill, and the ID counter procedure `pPatternIDGenerated` mixes two styles (docs/registration-contract.md, ID analysis):
- atomic single `UPDATE ... SET @var = ...`: PAT, VST, BLL, BLLCRECLI (read in the procedure);
- read-then-guarded `UPDATE ... WHERE IncrVal = @old`, which leaves the ID NULL when the guard misses: LINV, BAR, PRN (and CLIPAT per its guards);
- the duplicate check (`pGetURNIDValidation_101`) is a read before the insert, so two requests for the same new patient can both pass it.
None of this has been tested under parallel load. The rollback-only trials cannot test it (one connection, one transaction).

## What will be measured (all with synthetic data, in the seeded SYNDEV tenant)
**A. ID generator, called directly and in parallel (committed counters).** For each of PAT, VST, TK, BLL, BLLCRECLI, LINV, BAR, PRN: 16 parallel workers, 20 calls each (320 calls per type), each call on its own connection and autocommit, exactly how the procedure is used in production. Checks: no NULL IDs, no duplicate IDs, final counter equals the starting value plus the number of calls (no lost updates), errors and deadlocks counted.
**B. Registrations in parallel through the real adapters and handler.** 24 simultaneous registrations with different patients: all succeed, patient, visit and bill IDs unique and non-NULL, row counts consistent (1 subject, 1 encounter, 1 bill, 1 order per registration), no deadlocks.
**C. Same patient registered concurrently (the duplicate race).** 12 simultaneous requests with the same identifier and different idempotency keys. Expected by analysis: more than one may succeed. The result is a measurement; if duplicates appear, that confirms a design flaw to fix (the service would need to serialise registrations per identifier, or the database needs a unique index, which needs your approval).
**D. Same idempotency key concurrently.** 12 simultaneous requests with the same key and body: exactly one registration, the others get the original result or "in progress" (development in-memory store; Redis is not available).

## How
1. Extend the existing `Registration.Trial` console project with a second mode (`concurrency`), keeping the rollback-only mode as the default. The new mode refuses to run unless: the database is `LIMS` on LocalDB, the SYNDEV tenant exists, `Subject` is empty, and an explicit `--commit-synthetic-data` flag is passed. It reads the tenant, branch and user numbers of SYNDEV from the database and the connection string from `LIMS_TRIAL_CONNECTION`.
2. Prerequisite: `seed-dev.sql` committed (a new SYNDEV tenant). Part A adds its own counters for the extra pattern types through the harness; cleanup removes them (PatternIDGenerate is already in the cleanup list).
3. Run, then print a result table per scenario, then run `cleanup-dev.sql` (dry run first, then execute, as before).

## Approvals needed, in order
1. This plan, then I write the harness (no database access) and unit-check it.
2. Run the seed (commits synthetic rows).
3. Run the concurrency harness (commits many synthetic registrations and counter updates).
4. Run the cleanup dry run, then the cleanup.

## Risks and limits
- Another seed and cleanup cycle adds more rows to the two temporal history tables (Analyte, PriceList) that you chose to leave: about 4 more.
- LocalDB is a single local process; results show whether races exist, not production-scale behaviour. A race that does not appear in 300 calls is not proof of safety.
- Deadlocks or timeouts are recorded as findings, not retried silently.
- The harness cannot test the production OAuth login, Redis, or other app instances (the in-memory idempotency store is per process).
- Identity numbers advance again.

## Status
- Harness written: `tools/Registration.Trial/ConcurrencyTrial.cs`, started with `concurrency --commit-synthetic-data` (the default mode of the Trial project is still the rollback-only trial). It builds; it has not been run against the database. Guards: database LIMS on LocalDB, exactly one SYNDEV tenant, Subject empty, explicit flag.
- Scenario A inserts its own counters for BLLCRECLI, LINV, BAR and PRN if missing (cleanup already covers PatternIDGenerate).
- Scenarios B to D use the production seam (`SqlConnectionSource`, each registration in its own transaction) with the thread-safe in-memory idempotency store.
- Side fix while building it: `VisitDto.EncounterType` is now `string?` in the contract (it was declared non-nullable although optional; the earlier MVC 400 came from this). The MVC implicit-required suppression stays, so the validator remains the single owner of validation. 111 .NET tests still pass.
- Remaining approvals: run `seed-dev.sql`, run the harness, run the cleanup dry run and the cleanup.

## Results (run once, you approved; tenant 2002, committed synthetic rows, in-memory idempotency)
A. pPatternIDGenerated, 16 workers x 20 calls (320) per type, one connection per call:
| Type | NULL IDs | Duplicate IDs | Errors | Counter moved / expected | Verdict |
|---|---|---|---|---|---|
| PAT | 0 | 0 | 0 | 320 / 320 | safe in this run |
| VST | 0 | 0 | 0 | 320 / 320 | safe in this run |
| BLL | 0 | 0 | 0 | 320 / 320 | safe in this run |
| BLLCRECLI | 0 | 0 | 0 | 320 / 320 | safe in this run |
| TK | 286 | 0 | 0 | 34 / 320 | FINDING: 89% of calls returned no ID |
| LINV | 287 | 1 | 0 | 33 / 320 | FINDING: NULL IDs and a duplicate |
| BAR | 287 | 1 | 0 | 33 / 320 | FINDING: NULL IDs and a duplicate |
| PRN | 286 | 0 | 0 | 34 / 320 | FINDING: 89% of calls returned no ID |
No deadlocks or SQL errors anywhere. TK was predicted safe and is not: it belongs to the read-then-guarded group with LINV, BAR and PRN (the visit-token call inside `pInsertRegistrationSubject_101`).
B. 24 parallel registrations of different patients: 24 of 24 succeeded; 24 distinct patient IDs, visit IDs and bill numbers; 24 Subject rows. The cash slice (PAT, VST, BLL) holds up under this load.
C. 12 simultaneous requests for the SAME new patient with different keys: all 12 succeeded and 12 Subject rows with that identifier exist. FINDING: the duplicate check is not safe under concurrency (read before insert, no unique constraint). This affects the service as designed.
D. 12 simultaneous requests with the SAME idempotency key and body: exactly 1 registration (1 Subject row, 1 bill); the other 11 got `idempotency-in-progress`. Correct for the in-memory store.
Events published 37 of 37 expected (24 + 12 + 1). Total committed synthetic patients: 37.

## Proposed fix for C (not built; needs your approval)
Serialise registrations that share an identifier with a SQL Server application lock, no schema change: inside the registration transaction `SqlRegistrationStore` calls `sp_getapplock` (Exclusive, owner Transaction, short timeout) on a resource derived from tenant, identifier type and value (hashed), then re-runs `pGetURNIDValidation_101` on the same transaction, and only then calls `pInsertRegistrationDetails`. The lock is released automatically on commit or rollback and works across API instances. A non-zero duplicate outcome becomes the same 409 as today; a lock timeout becomes a retryable 503. The existing pre-check in the handler stays as an early, advisory answer. To verify: rerun scenario C expecting 1 success and 11 duplicates, and add unit tests for the mapping.
## Open question for TK, LINV, BAR, PRN
These four are legacy counter defects. The registration slice uses TK only when the subject procedure reaches its token branch (tenant configuration not identified yet); LINV, BAR and PRN are not on the cash path. Options: leave (document), or serialise registrations per branch with another application lock when token numbers are in use. Changing `pPatternIDGenerated` is not allowed without your approval.
