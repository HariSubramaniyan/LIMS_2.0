# Seed and rollback-trial plan (PLAN ONLY, nothing written or run)

Goal: let the registration procedures run against the schema-only local `LIMS` database (`(localdb)\MSSQLLocalDB`) so the Step 6 adapters can be checked, without leaving any data behind.

## Findings that shape the plan (CONFIRMED by read-only checks)
- `LIMS` has 929 tables and 3,312 procedures but zero rows in every master and transactional table checked (docs/decisions.md #28).
- Legacy tables are almost all nullable: in the registration tables read, there are no NOT NULL columns without defaults, and in Analyte only `IsCritical` and `ReleaseHours`. So seed rows are easy to insert; what is hard is the logic that must find matching rows.
- The procedures reachable from `pInsertRegistrationDetails` contain no `BEGIN TRAN`, `COMMIT` or `ROLLBACK`, and no external side effects (no xp_cmdshell, mail, OPENROWSET, linked servers, BULK INSERT, sp_OA). Two of them (`pCheckClientCreditLimit_101_editupdate`, `pInsertRegistrationBill_101`) use `DROP TABLE`, to be checked that it targets temp tables only before any run. One caller, `pInsertRegOrderList_101`, and its callees were not in my reachability list because of a pattern miss on its definition; they must be added to the side-effect check before any run.
- Identity values and sequence-like effects are not rolled back; table rows and counters in `PatternIDGenerate` are.

## Design: one transaction that always rolls back
Each run is a single script: `BEGIN TRAN`, seed rows, call the Step 6 flow (duplicate check, pricing procedure, `pInsertRegistrationDetails`), `SELECT` what came back and what was written, then `ROLLBACK`. `LIMS` stays empty after every run. A failure in the middle also ends in rollback (the script uses TRY/CATCH and rolls back in the CATCH). Nothing is committed, no table or column is created, no schema changes. Synthetic values only: tenant "Synthetic Tenant", patient "Test Patient", identifier "SYN-…".

## Rows the first attempt would seed (best static estimate; iteration expected)
| Table | Why | Notes |
|---|---|---|
| TenantList, TenantBranches | tenant and branch lookups, timezone, `dbo.CurrentDateTime(branch)` | one tenant, one branch, active; IDs derived from identity values captured in variables, not hard-coded |
| Users | UserNo for audit and `USR`+number | one synthetic user |
| Department, Analyte (+ AnalyteInfo if joined), Sample/container masters used by the order step | an orderable service with `AnalyteISOrderable`=1, `IsActive`, `Status`=1 | one analyte; `IsCritical`, `ReleaseHours` set |
| PriceList, PriceListServices | default price list (`IsDefaultPriceList`=1, effective window covering today, `ParentNO` empty) and one price for the analyte | one list, one price; BranchPriceListMapping left empty so the default-list path is used |
| PatternIDGenerate | PAT, VST, BLL (atomic types); TK and others only if a run shows they are needed | synthetic prefixes, lengths and increments; no BAR, PRN or LINV unless required |
| ConfigKey, ConfigValue | only keys the chain queries and requires; defaults otherwise (IsTenantBasedPNO, IsTenantBasedVNO, IsRegistrationBarcode, 24hrsrestictvisit, OnedayRestrictReason stay absent so the plain paths run) | decided per failure |
| CurrencyTenantMap, Country/State/City | currency id for the bill, name lookups for output | minimal rows |
Not seeded: insurance, camp, VMS, customer price lists and CLI referrals (cash walk-in only), HL7/Riayati/NABIDH configs, loyalty, privilege cards, gateway.

## Run protocol
1. I write `seed-trial.sql` in the workspace and show you the whole file, the table list and the exact command.
2. You approve one run. I run it with `sqlcmd` (Windows authentication, `-b`, a 60 second timeout) against `LIMS` on the local server only and report the output: errors, returned columns, generated IDs, and a before/after row count proving nothing remained.
3. If it fails, I show the error and the proposed seed fix; you approve the next run. Expect several rounds.
4. Success criteria: the pricing procedure returns rows with the expected columns; `pInsertRegistrationDetails` returns BillNo, SubjectId, PrimaryEncounterID and SubjectEncounterNo (or I learn the real names); IDs follow the seeded patterns; after ROLLBACK every table count is back to 0.
5. A concurrency trial of the ID generators and a duplicate-check trial (outcomes 1 to 4) would be separate scripts, each with its own approval.

## What this does not cover
Behavior with real tenant configuration and real price data, Redis, the Angular page, permissions in the real menu, and tenant-specific legacy branches (tenants 172 and 188). It also cannot prove behavior under concurrent load unless a separate trial is approved.

## Status: script drafted, NOT run (pre-run checks done)
- Draft: `sql/seed-trial.sql`. Every INSERT column and every selected column was checked against the schema export (0 missing).
- Side-effect check on the 30 procedures reachable from the orchestrator, including `pInsertRegOrderList_101`, `pInsertRegOrdersDetails_101` and `pGetPatternIDDepartmentGenerate`: no external effects, no `BEGIN TRAN`, `COMMIT` or `ROLLBACK`, and the only `DROP TABLE` statements target temp tables (`#Final`, `#SubBillDetail`, `#SubjectEncounter`, `#SubjectBillDetailsNoTEMP`, `#OrderXML`, `#SampleXML`).
- The script refuses to run unless the database is `LIMS` on a LocalDB server and `Subject` is empty.

## Run log
1. Run 1 (approved): `sqlcmd` without `-I` failed at the first INSERT with Msg 1934 (QUOTED_IDENTIFIER is off by default in sqlcmd; the tables have computed columns, so it must be on). Nothing was written: afterwards no open transaction and TenantList, TenantBranches, Users, PatternIDGenerate and Subject all had 0 rows. Fix: add `-I` to the command (no script change). Needs your approval for the retry.

2. Run 2 (approved retry with `-I`): the whole script ran to its normal end and rolled back. Results (synthetic data; every count after rollback was 0 for all 15 tables):
   - Guards passed. Seed inserted without any NOT NULL or logic failure on the first attempt (tenant 1, branch 1, user 1, analyte 1, price list 1).
   - `pGetURNIDValidation_101` returned 0.
   - `pGetRegistrationServiceDetails` returned one row, rate 100, with the 28 columns: ServiceID, ServiceCode, ServiceName, CPTCode, LoincCode, ServiceAmount, ServiceType, IsDiscountable, IsQuantityChange, IsAmountEditable, GroupContainingAnalytes, AnalyteExistsInGroups, NonOrderableGroups, DepartmentName, IsFreeService, PriceListNo, IsOutsource, ServiceNo, DepartmentNo, DiscountType, Discount, Net, IsMaternalInfo, IsNewBornScreening, HasComponents, IsallowzeroBilling, Sex, IsPreAuth. This matches what `SqlPricingService` reads, and a null ServiceID works for an analyte (the procedure returned the ID itself).
   - `pInsertRegistrationDetails` ran inside the transaction and returned one result set with these columns, including SubjectNo, SubjectID, SubjectEncounterID, SubjectEncounterNo, Billno, BillPaymentsID, primaryid, primaryencounterid, grossamount, NetAmount, DueAmount, DiscountAmount, CollectedAmount and a generated `Password` column. Rows written: Subject 1, SubjectEncounter 1, SubjectBill 1, SubjectBillDetails 1, BillPayments 1, OrderSet 1, Orders 1, Orderlist 1, AuditTrial 1; SubjectDues 0 (nothing due) and BarcodePrinter 0 (IsRegistrationBarcode not set).
   - IDs: PAT counter gave patient display ID SP000001, VST gave visit display ID SV000001, BLL gave bill number SB000001; internal IDs SUB1, VST1; counters inside the transaction were PAT 1, VST 1, BLL 1, TK 0 (TK was not needed). All counters rolled back.
   - The procedure returned a generated patient-portal `Password` value in its result set (observed; value not recorded). The new service must never read, return or log it.
   - EncounterType stayed NULL in SubjectEncounter although "OP" was sent: the subject procedure stores it only when tenant config IsHospitalID = 1 (CASE on @IsHospitalID, pInsertRegistrationSubject_101.sql lines 639, 663, 1048). The validator no longer requires it.
   - The response ID mapping changed: `subjectId` now carries the patient display ID (PrimaryID, e.g. SP000001) and `encounterId` the visit display ID (PrimaryEncounterID), not the internal SUB1/VST1.
   The single-patient success path is therefore confirmed on synthetic data, with config-dependent branches (IsHospitalID, barcode, tenant-based ID modes) not exercised. Not yet tested: duplicate outcomes 1 to 4, ID concurrency, failure and rollback behavior mid-call, quantity above 1, bill-level discount, client referral and price list inputs, the DOB format variants, and a run through the .NET adapters instead of T-SQL.

3. Run 3 (approved): adapter trial `tools/Registration.Trial` (real `SqlDuplicateChecker`, `SqlPricingService`, `SqlRegistrationStore` and the real handler, in one outer transaction, rolled back; idempotency and events in-memory). All 19 checks passed: duplicate check None for a new identifier; analyte priced gross 100, net 100; unknown service rejected as service-unavailable; registration returned patient ID SP000001, visit ID SV000001, bill SB000001, net 100, paid 100, due 0, encounter number and one event; exactly 1 subject, encounter, bill, order, order line and payment written; replay returned the original result with no second subject; registered identifier returned SamePatientExists and None when the same patient's number was supplied; a second registration with the same identifier was refused with nothing written; afterwards the eight checked tables were all empty. Identity numbers advanced (the seeded tenant, branch and user were number 2 this time, as expected after rolled-back runs).
   Not yet covered: duplicate outcomes 2 to 4 (need the 24-hour config), ID concurrency, failure in the middle of the procedure chain, client referral and price list inputs, GRP and PRO services, IsHospitalID and barcode configuration, quantity above 1 and bill-level discount (rejected by the validator), and the API hosting layer.

## Open questions for you
1. Run against `LIMS` itself (empty, rolled back every time) or a separate copy? The plan assumes `LIMS` itself because nothing persists.
2. Is it acceptable that identity counters advance on every trial?
3. Should the trial also exercise the duplicate outcomes 1 to 4 (needs a committed-looking first registration inside the same transaction)?
