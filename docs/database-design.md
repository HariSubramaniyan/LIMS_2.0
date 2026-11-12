# Database compatibility and mapping (existing tables only)

No new tables, columns or constraints are proposed. Source: `D:\LIMS\LIMS_2.0\database-schema\LIMS2_Schema_Only.sql` (read as text) and Product procedures. The user confirmed the export is complete.

## Findings about the existing structure (CONFIRMED)
- Foreign keys: 9 in the whole database, none on registration tables. Relationships are by convention: SubjectNo, SubjectEncounterNo, SubjectBillNo, OrdersNo, OrderSetNo.
- No primary key, unique constraint or non-default index on Subject, SubjectEncounter, SubjectBill, SubjectBillDetails, BillPayments, SubjectDues, OrderSet. Orders and Orderlist have a unique index on the identity column only. Consequence: the database does not prevent duplicate SubjectID, BillNo or patient rows, and lookups by SubjectNo/SubjectEncounterNo are unindexed.
- Public IDs are computed columns over identity numbers.
- Tenancy columns are dual (string and numeric), complete mapping per table not yet verified.
- PatternIDGenerate has no unique rule on tenant, branch and pattern type.
- IDs and numbers use `bigint` for SubjectEncounterNo/SubjectNo in child tables but `int` identity in parents: range mismatch only matters past 2^31 rows.

## Table mapping for the slice (names CONFIRMED; roles from procedures)
| Registration concept | Table | Written by |
|---|---|---|
| Patient | Subject | pInsertRegistrationSubject_101 |
| Visit/encounter | SubjectEncounter | pInsertRegistrationSubject_101 (encounter identity via SCOPE_IDENTITY :1061); EncounterStatus set to OPEN in order proc :133 |
| Order | OrderSet, Orders, Orderlist | pInsertRegistrationOrder_101, pInsertRegOrderList_101 |
| Sample/barcode rows | OrdersSampleRegistration, BarcodePrinter | pInsertRegistrationOrder_101 |
| Bill | SubjectBill, SubjectBillDetails, BillPayments, SubjectDues | pInsertRegistrationBill_101 |
| IDs | PatternIDGenerate, PatternIDBranchGenerate | pPatternIDGenerated |
| Config | ConfigKey, ConfigValue | read by the procedures |
| Tenant/branch | TenantBranches, CustomerList | read by pPatternIDGenerated |
| Orchestration log | SinglePageRegistrationLogDetails, SinglePageRegistrationChildLogDetails | pInsertRegistrationDetails |

## Compatibility analysis
1. Reuse is feasible without schema change: the procedures write all required tables.
2. Gaps the service must cover in code or by approved change (nothing changed now):
   - Duplicate prevention cannot rely on constraints. Options (need approval): enforce in the transaction with explicit locks/checks, or add a unique index. A new index changes an existing structure and is NOT done without approval.
   - Index absence: measure on the test database before deciding.
   - No FKs: orphan prevention depends on one transaction.
3. Unverified: effect of wrapping the procedures in one outer transaction, procedure parameter lists versus the new DTOs, and the numeric tenant columns on SubjectBill, SubjectBillDetails, SubjectEncounter.
4. Data is not read from any database; no connection has been made. The test database name is still not given.

## Additional table/column requests
None at this time. If duplicates cannot be controlled safely with the existing structure, I will document the reason and wait for approval.
