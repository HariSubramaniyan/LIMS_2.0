# Test plan (draft)

Safety: synthetic data only; local/test database only; no production connection; only approved commands.

1. Characterization: run legacy and new paths against a test SQL Server with synthetic data; compare rows written and identifiers generated (RegistrationNew and pInsertRegistrationDetails). Requires schema: currently UNKNOWN.
2. Validation (mocks): required fields, formats, ordered-service existence, price recomputation.
3. Authorization (mocks): browser-supplied tenant/branch rejected; user without permission denied; cross-tenant access denied.
4. Atomicity: induced failure after subject, after order, after bill leaves no partial registration.
5. Concurrency: parallel registrations never share patient ID, visit ID, or barcode. PAT looks atomic (single UPDATE capturing the new value); LINV reads then updates conditionally and can leave PatternID unset; other types not yet read. Test every ID type used in slice one.
6. Idempotency: repeated submit with same key returns the original result and creates nothing new.
7. Privacy: logs and error bodies contain no patient data.
8. Duplicate detection: each confirmed legacy rule has a case.

9. ID-generator matrix: for PAT, VST, BLL, BLLCRECLI, LINV, BAR, PRN run parallel calls on a test database; assert unique non-NULL IDs (LINV/BAR/PRN are expected to be at risk).
10. Procedure atomicity: wrap the legacy subject, order and bill procedures in one caller transaction on a test database and verify rollback leaves no rows and (separately) shows counter gaps.
11. Barcode: post-commit generation is retryable and does not duplicate BarcodePrinter rows.
12. Redis (only if approved): tenant-scoped keys, invalidation, no cross-tenant hits.

13. Missing-constraint safety: because the export shows no PK/unique/index on Subject, SubjectEncounter and SubjectBill, test duplicate SubjectID/BillNo creation under concurrency and duplicate PatternIDGenerate rows, and measure lookups by SubjectNo/SubjectEncounterNo without indexes.
14. Schema conformance: assert every column the new code writes exists with a compatible type/length in the test database (for example BillNo nvarchar(35), FirstName nvarchar(500)).

15. Duplicate outcomes: cases for pGetURNIDValidation_101 results 0, 1, 2, 3, 4 including precedence (2 before 3 before 4 before 1) and each config flag combination.
16. Contract: client-supplied tenant, branch, user, totals, IDs rejected or ignored; replay with the same Idempotency-Key returns the same body; reuse with a different body returns 409.
17. Length conformance: first name, middle name, URN ID and nationality at and just over the DTO limits (procedure parameters are larger than some columns).

18. UI end-to-end (synthetic data): register a patient with one service; duplicate warning for outcomes 1-4; retry after a simulated timeout reuses the idempotency key and shows one registration; 403 and 422 messages; keyboard-only completion; form-config toggles show/hide fields; browser never sends tenant, branch, user or totals (check request payloads).

19. Characterisation (needs your approval because it writes): call pInsertRegistrationDetails inside a transaction that is always rolled back, with synthetic data, and compare the returned columns, generated IDs and rows with a legacy-style payload; verify the result-set column assumptions (BillNo, SubjectId, PrimaryEncounterID, SubjectEncounterNo) and the DOB format.
20. Pricing adapter (read-only, can run on LIMS with your OK): call pGetRegistrationServiceDetails for a few real ANA, GRP and PRO services with a null ServiceID and confirm rows, columns and rates.
21. Duplicate adapter (read-only): call pGetURNIDValidation_101 with synthetic identifiers that do not exist and expect 0.

Status of items 20 and 21 (run read-only on the local LIMS database): the duplicate procedure executes and returns 0 for a synthetic identifier; the pricing procedure executes and returns no rows because the database holds no master data. Neither confirms the pricing result columns or rates. Items 19 to 21 need synthetic seed data first (tenant, branch, ConfigKey/ConfigValue, PatternIDGenerate rows for PAT, VST, BLL and others, a price list with prices, and a few services).

Environment rule: only the existing test/local SQL Server; no connection has been verified yet. If unavailable or schema access is missing, stop and report; request a schema-only export.
Unverified until a test database and schema exist: items 1, 4, 5, 8, 9, 10, 11.
