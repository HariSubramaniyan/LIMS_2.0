# Registration contract (draft, evidence-based)

Labels: CONFIRMED (seen in Product files), INFERRED, UNKNOWN. Line numbers are from the discovery pass and should be re-verified before implementation.

## Legacy flows (CONFIRMED)
| Flow | Entry | Behavior |
|---|---|---|
| RegistrationNew | `RegistrationNewController.cs` InsertBillingRegistration (~:57), InsertBillingRegistrationactual (~:80) | Three separate stored-procedure calls (subject, order, bill); no DB transaction; compensating `PResetRegistrationOrder` on failure |
| PatientRegistration | `PatientRegistrationController.cs` InsertRegistrationDetails (:68) | Single orchestrator `pInsertRegistrationDetails` (1,415 lines): subject (`pInsertRegistrationSubject_101`) → order (`pInsertRegistrationOrder_101`) → bill (`pInsertRegistrationBill_101`, cash path); insurance, integrations, prior-request sync also live here. No BEGIN TRAN/COMMIT/TRY/THROW found. Step markers (SubEnd/OrdEnd/BillEnd) go to `SinglePageRegistrationChildLogDetails`. |
| Legacy | `RegistrationController.cs` / `pInsertSubjectRegistration_101` | Older path |

Which flow a tenant uses is driven by DB menu data: UNKNOWN.

## Identifier generation (CONFIRMED)
Generated inside SQL by `pPatternIDGenerated` using the `PatternIDGenerate` / `PatternIDBranchGenerate` tables and `fnGetIDwithPattern`. Types seen: PAT, CLIPAT, CMP, VST, TK, LAB, BLL, TMBLL, BLLCRECLI, LINV. SubjectNo and SubjectEncounterNo are IDENTITY columns (SCOPE_IDENTITY in the subject procedure).
- PAT: single `UPDATE ... SET IncrVal=IncrVal+Increament_By, @var=...` captures the new value in one statement, so it is atomic for that type (CONFIRMED). My earlier "race" inference is mostly refuted for PAT.
- LINV: reads the counter, then updates `WHERE IncrVal=@old`; if the update misses, PatternID stays unset (CONFIRMED by reading; behavior under load untested).
- VST, TK, BLL, LAB and other variants: NOT YET READ. Concurrency test remains in the plan.
- Config-dependent: `IsTenantBasedPNO` = 1 shares patient IDs across branches; `URNNoasPatientID` uses the URN as the patient ID; collection-center branches are swapped for the customer's branch.
- The subject procedure returns four IDs as one comma-joined string split by position (SubjectID, EncounterID, SubjectNo, EncounterNo). Fragile; do not carry over.

## Legacy defects to NOT carry over (CONFIRMED unless noted)
- Client-supplied tenant/branch influences data access (`RegistrationLISDAL.cs` :361-379: a request TenantNo/TenantBranchNo > 0 overrides the user context, and the ID string is built as "TNT"+n / "TNB"+n).
- Pricing is client-supplied: service rate, discounts, gross/net amounts, payments and PriceListNo come in the payload (`pInsertRegistrationDetails.sql` ~:1060-1100). No recomputation from master data.
- No transaction across subject/order/bill in either flow, so partial registrations are possible.
- Duplicate checks are not enforced in the registration procedure: the Emirates ID check is commented out (`pInsertRegistrationSubject_101.sql:791`). Duplicates are separate lookup endpoints the UI calls first (`GetLabIDExists` :1289, `URNIDExists` :1312, `ABHANumberExists` :1330). Each rule still needs extraction.
- Barcode generation runs only when tenant config `IsRegistrationBarcode` = "1" (`RegistrationNewController.cs:114`).
- Errors swallowed in places; request logged with patient data.
- Barcode element read before the empty check (`PatientRegistrationController.cs` :77 vs :91).
- Hard-coded TNT<n> tenant branches.
- Missing [Authorize]/permission checks on some actions (to be re-verified per action).

## Proposed new contract (DRAFT, needs approval)
Request: demographics, visit details, ordered services (IDs only), payer reference. No tenant, branch, user, or price fields from the client.
Server derives: tenant, branch, user from the authenticated principal; prices from master data; identifiers from the generator.
Response: registration reference and identifiers only; no demographics echoed.
Errors: structured, no patient data.
Atomicity: one transaction for subject + visit + order + bill.
Idempotency: client-supplied key; duplicate submit returns the original result. (Legacy has none: intentional difference.)

Contract caveat: "services as IDs only" needs a master-data source for price lists. Not located in Product yet.
Out of slice one unless approved: insurance, HL7/Riayati/NABIDH integrations, prior-request authorizations, maternal-info fields.

## Approved decisions (user, latest)
1. Database: reuse the existing SQL Server structure and stored procedures. No new schema or tables; no changes to existing tables without explicit approval. Any genuinely needed table/column is documented and waits for approval.
2. Broker: undecided. Architecture stays event-driven and broker-agnostic; document where async events are needed; no broker dependency in the Registration implementation.
3. Identity: ASP.NET Core OAuth 2.0 / JWT bearer, role + permission authorization, secure tenant/branch/user resolution, extensible to OIDC later. No Keycloak/Entra/Duende now.
4. Test SQL Server: reuse the existing test/local environment only; never production; stop and report if unavailable; request a schema-only export if needed.
5. Read-only discovery authorized. Documentation only until implementation is approved.

## Verified procedure mapping (CONFIRMED by reading Product SQL)
| Step | Procedure | Evidence |
|---|---|---|
| Orchestrate (single page) | `pInsertRegistrationDetails` | takes JSON SubjectEntity/BillingEntity; no transaction |
| Subject + encounter | `pInsertRegistrationSubject_101` | calls pPatternIDGenerated for CMP/CLIPAT/PAT (:747-783) and VST/TK (:973-1025); SCOPE_IDENTITY for SubjectNo (:826) and encounter (:1061); queues HL7/Riayati/NABIDH rows by config (:1215-1253) |
| Order | `pInsertRegistrationOrder_101` | inserts OrderSet (:152), Orders (:160), sample registration (:242), BarcodePrinter (:256-279); sets encounter OPEN (:133); calls `pInsertRegOrderList_101`, `pInsertDigitalConsent`, `pInsertTATTransaction` (REG/EB/PAG1) |
| Order lines | `pInsertRegOrderList_101` | multiple INSERT INTO Orderlist variants (profile/analyte/group); no transaction |
| Bill | `pInsertRegistrationBill_101` | bill number via pPatternIDGenerated TMBLL/BLLCRECLI/BLL (:395-404); SubjectBill (:408), SubjectBillDetails (:300/:422), BillPayments (:547), SubjectDues (:573/:583), loyalty, credit-limit and EMR queue calls; no transaction |
| Edit/reset | `PResetRegistrationOrder` (via RegistrationLISBL.ResetRegistrationOrder) | compensating cleanup in RegistrationNew |
| Duplicate lookups | `pCheckABHANumberExists_101` (RegistrationLISDAL.cs:4524/:4558); URNID and LabID lookup procedures NOT yet located | |
| Audit | `pInsertAuditTrail` (called from orchestrator :1337/:1383 and bill :914/:933) | procedure body not read |

## Tables referenced by those procedures (names CONFIRMED; columns, constraints, indexes UNKNOWN)
Subject, SubjectEncounter, SubjectBill, SubjectBillDetails, SubjectBill_History, SubjectBillDetails_History, BillPayments, SubjectDues, DispatchQueue, BookingServices, OrderSet, Orders, Orderlist, OrdersSampleRegistration, BarcodePrinter, PatternIDGenerate, PatternIDBranchGenerate, ConfigKey, ConfigValue, TenantBranches, CustomerList, SinglePageRegistrationLogDetails, SinglePageRegistrationChildLogDetails, PriorRequestSubject(+_History), SubjectInsurance, LoyaltyLog, LoyaltyPoints, BillCancel(+details), PRDocumentRequest, SubjectPrivilegeCardMapping.
Relationship keys seen in column use: SubjectNo, SubjectEncounterNo, SubjectBillNo, OrdersNo/OrdersID, OrderSetId, plus tenant keys in both numeric (TenantNo/TenantBranchNo) and string (TenantID/TenantBranchID) forms. Foreign keys, constraints and indexes: UNKNOWN (no table scripts in Product; needs schema-only export).

## Schema evidence from `D:\LIMS\LIMS_2.0\database-schema\LIMS2_Schema_Only.sql` (read as text; no database connection)
Export contents (CONFIRMED): about 930 table definitions, 1,800+ procedures, 59 functions and views; no top-level data INSERT batches (the 7,313 INSERT statements are inside procedure bodies).
- Foreign keys: 9 in the entire export, none on registration tables. Subject, encounter, bill, order and payment links are by convention only (SubjectNo, SubjectEncounterNo, SubjectBillNo, OrdersNo, OrderSetNo, tenant keys), not enforced by the database.
- Public IDs are computed columns over IDENTITY numbers: SubjectID, SubjectEncounterID, SubjectBillID, SubjectBillDetailsID, OrdersID, OrderSetID, OrderListID, BillPaymentsID, SubjectDuesID, BarCodeID, Pattern_ID, ConfigValueId, ConfigKeyID, TenantBranchesID.
- Tenancy is dual on each table: string (TenantID, TenantBranchID) and numeric (TenantNo, TenantbranchNo); confirmed with both forms: Subject, Orders, OrderSet, BillPayments, SubjectDues, ConfigValue; string only: PatternIDGenerate, PatternIDBranchGenerate; numeric only: OrdersSampleRegistration; SubjectBill, SubjectBillDetails and SubjectEncounter show string forms in the columns I read and their numeric forms are not yet verified.
- Keys found in table definitions: PRIMARY KEY on OrdersSampleRegistration (RegistrationSampleNo), BarcodePrinter (BarCodeID), PatternIDGenerate (Pattern_ID, a computed column), ConfigValue (ConfigValueId); UNIQUE NONCLUSTERED on Orders (OrdersNo) and Orderlist (OrderListNo).
- No primary key, unique constraint or non-default index found for Subject, SubjectEncounter, SubjectBill, SubjectBillDetails, BillPayments, SubjectDues, OrderSet, PatternIDBranchGenerate. The whole export has only ~290 CREATE INDEX statements. The user confirmed the export is complete, so the legacy database genuinely lacks them.
- `PatternIDGenerate` has no unique constraint on (TenantID, TenantBranchID, PatternType): duplicate rows would make the counter UPDATE hit more than one row.
- Key columns used by registration (CONFIRMED from column lists): Subject (SubjectNo identity, TitleCode, FirstName, MiddleName, LastName, FullName, GenderCode, DOB, Age, MobileNumber, EmailID, URNID/URNIDCode, MRDID, PrimaryID, Nationality, STATUS, TenantID/TenantBranchID, TenantNo/TenantbranchNo); SubjectEncounter (SubjectEncounterNo identity, SubjectID, EncounterType, EncounterStatus, PrimaryRefferralTypeCode/ID, PrimaryPhysicianID); SubjectBill (GrossAmount, ItemLevelDiscount, PriceDiscountAmount/Percentage, DiscountTypeCode, DiscountApprovedBy, RoundOff, NetAmount, IsDue, IsCancelled, BillNo nvarchar(35)); SubjectBillDetails (ServiceID/ServiceNo, ServiceRate, ServiceQuantity, ServiceAmount, ServiceDiscountValue, ServiceNetAmount, PriceListID); BillPayments (PaymentModeCode, PaidAmount, ...); Orders (OrdersNo, OrderCode, OrderStatus, SubjectEncounterNo, OrderSetNo, ...).
- `password =` text appears in 57 places in procedure bodies (mostly login, password-update and portal procedures as parameters). Hard-coded values cannot be ruled out in several (for example pInsert_Integration_AutoCommonReq_101, pInsertDueClears_101, PInsertmodalityResultsPacs_101, pSaveTenantEmailConfiguration, pInsertRegistrationDocument_101); values were not read or recorded. Reported by object and line only, for your review: lines 37033, 774996-775026, 795065-795087, 813131-813152, 826708, 925210 of the export.

## Pricing source and calculation flow (CONFIRMED by reading Product; browser totals only partly traced)
Price lookup is a stored procedure, not browser logic: UI search calls `PatientRegistration/GetServicesAutoComplete` (`pGetServicesAutoComplete`), selecting a row calls `PatientRegistration/GetRegistrationServiceDetails` (PatientRegistrationController.js :8346, `pGetRegistrationServiceDetails`, 529 lines, read-only SELECTs). Inputs: referral type, customer no (client), doctor no, payment type (Cash or Ins), service type (ANA analyte, GRP group, PRO profile), service no/id, optional price list id/no, receiver/payer/network (insurance only), TenantNo, TenantBranchNo.
1. Price list selection for Cash (:70-130):
   - Caller supplied price list id: that list if active and parent-less (`ParentNO` empty) for the tenant.
   - Else referral type CLI (client): the client's active `CustomerPriceList` rows valid today for the tenant and `ConfigValue ISTenantBranchPL` branch, billing-type lists only, by preference.
   - Else (walk-in): `BranchPriceListMapping` default list for the branch if the tenant uses that table (effective-date window), otherwise the default `PriceList` of the tenant/branch (`IsDefaultPriceList`=1, effective window, no parent).
   - No price list found: the procedure returns nothing (UI shows "inactive service").
2. Rate: `PriceListServices.Amount` for (price list, service no, service type) with `Status=1`; the service must be active and orderable in Analyte/Groups/Profiles and its Department.
3. Client-specific discount or flat price: when `CustomerPriceListServiceMapping` has a row for (customer, tenant, branch, service or its department, referral type) the procedure applies `Type` (FLAT replaces the rate; INC increases; otherwise decreases) with `PaycutType` P (percent) or A (amount) and `AppliedValue`.
4. Output per service: ServiceAmount (rate), Discount, Net, IsDiscountable, IsQuantityChange, IsAmountEditable, IsFreeService, PriceListNo, department, group/profile overlap flags (NonOrderableGroups, GroupContainingAnalytes, AnalyteExistsInGroups used to block double ordering), CPT/LOINC codes.
5. Insurance path (out of slice one) multiplies by a receiver-network factor.
Browser side (CONFIRMED to exist, NOT fully traced): line net = amount minus discount (percent or amount), gross = sum of line amounts, net = gross minus discounts, cash round-off is preview only ("save still sends RoundOff=0 until due is fully cleared", PatientRegistrationController.js :7548); there are several code paths (:6680-6700, :7525-7640, :8423-8451). The exact cash gross, bill-level discount and round-off rules the server must reproduce are therefore NOT yet documented; the Step 3 contract must not claim them.
Consequences for the design: the service can resolve rates by calling `pGetRegistrationServiceDetails` (a read-only query) with TenantNo and TenantBranchNo from the token; the request must carry service TYPE (ANA/GRP/PRO) as well as service number, the referral type and customer, and an optional price list; bill-level discount approval and rounding rules remain open.
Group/profile overlap rules (`NonOrderableGroups`) are enforced only in the browser today; the server must enforce them too.

## Trial results (CONFIRMED by a rollback-only run on synthetic data, see seed-plan.md)
- pInsertRegistrationDetails result columns include Billno, primaryid (patient display ID), primaryencounterid (visit display ID), SubjectID/SubjectEncounterID (internal), SubjectEncounterNo, grossamount, NetAmount, DueAmount, DiscountAmount, CollectedAmount and a generated Password. The Password must never be returned or logged.
- EncounterType is persisted only when tenant config IsHospitalID = 1.
- Rows written for one cash registration: Subject, SubjectEncounter, SubjectBill, SubjectBillDetails, BillPayments, OrderSet, Orders, Orderlist, AuditTrial; BarcodePrinter only with IsRegistrationBarcode; SubjectDues only when an amount is due.

## Additional orchestrator findings (CONFIRMED, Step 6)
- pInsertRegistrationDetails contains a hard-coded tenant/client block: when (ClientNo = 5100 and TenantNo = 188) or (ClientNo = 5724 and TenantNo = 172) it copies external IDs from PriorRequestSubject into Subject, SubjectEncounter and Orders (about :1272-1290). Tenant-specific legacy behavior the new service does not reproduce; needs a decision.
- The procedure reads these JSON groups: Demographics, Identification, Communication, Insurance, DiagnosisLst, Referral (ClientNo, ClientName, DoctorNo, DoctorName, PrimaryRefferralType, PriceListNo), objPatientAssessment, objMaternalInfo, ClinicalHistory, HomeCollection, and for billing DiscountEntity, GrossDetails, PaymentEntity, ServiceEntity, RequestNoEntity; top-level EncounterType, RoomDetails, HospitalDepartment, OrganisationName, CompanyName.
- The legacy DAL reads the procedure's returned result set by column name (BillNo, BillPaymentsID, CollectedDTTM, EmailID, FirstName, MobileNumber, SubjectId, PrimaryEncounterID and others). Which statement produces it and whether it includes SubjectEncounterNo is UNVERIFIED; the new store requires BillNo, SubjectId, PrimaryEncounterID and SubjectEncounterNo and rolls back otherwise.
- DOB reaches the procedure as NVARCHAR(20) text and is converted to datetime inside; the browser's format is unknown. The new code sends yyyyMMdd (locale independent). UNVERIFIED.

## ID analysis (updated)
Atomic single-statement counter (UPDATE ... SET @var): PAT, VST, BLL, BLLCRECLI (read at :78, :315, :647, and after).
Read-then-guarded-UPDATE (`WHERE IncrVal=@old`; PatternID stays NULL if the guard misses): LINV, BAR, PRN (and CLIPAT per its UPDATE guards at :200/:208).
BAR contains a hard-coded tenant branch (`@TenantID='TNT79'`, prefix-letter rollover). VST has a daily reset (IsReset=1) and modes via config IsTenantBasedVNO (0/1/2, 2 uses IsTenantBasedVNOBID). Counters commit immediately and are consumed even if registration later fails (gaps), because no transaction wraps them.
Sample barcodes are not made in the registration procedures: after the bill is saved, the controller calls `ManageSampleBL.GeneratePrePrintbarcode` (ManageSampleBL.cs:783) in a separate, non-atomic call, only when config `IsRegistrationBarcode`=1.

## Authorization evidence
`InsertBillingRegistration` (:57), `InsertBillingRegistrationactual` (:80) and `InsertRegistrationDetails` (:68) have NO `[Authorize]` attribute. Only 20 of 85 public methods in RegistrationNewController and 1 of 6 in PatientRegistrationController carry one (first at :143). Global filters (OwinBearerAuthenticationFilter, TenantScopeGuardFilter in LogOnly default) may cover this; effective behavior is UNKNOWN until the filter source is read. No permission checks found in the registration paths read so far.

## Existing database configuration (key names only; values deliberately not read or shown)
`CareData.App.Service/web.config` holds several connection-string entries (DefaultConnection plus localhost_CaretrakME_Connection variants) and a ResetDBConnection key. Which one is a test/local database is UNKNOWN. No connection was attempted.

## Proposed API contract (DRAFT, slice one)
`POST /api/v1/registrations` with header `Idempotency-Key`; JWT bearer; permission `registration.create` (name proposed, rules UNKNOWN).
Request: patient {title, firstName, middleName?, lastName, gender, dob or age+ageType, mobile?, email?, identifiers[{type,value}]}, existingSubjectNo?, visit {encounterType, referringClientNo?, doctorNo?, visitPurposeCode?}, services[{serviceNo, quantity}], payment {mode, amount?}, discount {type, value, approvedBy?}.
No tenant, branch, user, price, bill number, ID or barcode fields from the client.
Response 201: {subjectId, encounterId, subjectEncounterNo, billNo, netAmount, dueAmount, barcodeStatus}. 409 on duplicate with the existing registration reference; 422 structured validation errors; 403 permission or tenant mismatch.
`GET /api/v1/registrations/duplicates?...` for pre-checks (wraps the confirmed lookups).
Open: how services resolve to price lists (price-list source not located); insurance payer fields are out of slice one.

## Broker-agnostic event points
RegistrationCompleted (after commit; consumers: notifications, EMR/HL7 queues, TAT, barcode printing), PatientDemographicsUpdated, BillCreated. Legacy writes some of these as rows inside the procedures (HL7/Riayati/NABIDH, TAT, EMR queue); the new service must keep that behavior until each consumer is separately approved.

## Unknowns (blocking)
0. Message broker undecided (approved: stay agnostic). The deck does not mention Redis; its use is limited to tenant-scoped master-data caching if approved. SQL Server overrides the deck's PostgreSQL.
1. Schema export received and confirmed complete by the user: the core Subject/Encounter/Bill tables really have no PK/unique/index. Still to confirm: whether the 57 password-text hits are only placeholders.
2. Target stack: decided (.NET 10, Angular latest, SQL Server, Redis); Product proves only .NET Framework 4.8.1 / AngularJS.
3. Whether the new service calls the existing stored procedures or reimplements their SQL: they have no transaction, so calling them as-is cannot give atomicity unless the caller opens one transaction around all calls (needs approval and testing). DBEngine, Masters.BL, User.BL source absent.
3a. Price-list/service-mapping source (ServiceTable UDT exists; resolution not read).
3b. Which test database to use; no connection verified.
3c. Source of OwinBearerAuthenticationFilter / TenantScopeGuardFilter behavior, and permission model.
3d. Bodies of pInsertAuditTrail, pInsertDigitalConsent, pInsertTATTransaction, PResetRegistrationOrder, URNID/LabID lookup procedures not read.
4. Canonical flow among the three.
5. Permission and approval rules.
6. Required notifications, labels, receipts, audit events for slice one.
7. Availability of a local/test SQL Server and schema.
