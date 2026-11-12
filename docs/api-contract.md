# Registration API contract (Step 3 DRAFT for approval)

Labels: CONFIRMED (read in Product), PROPOSED (my design), UNKNOWN. No code; no database connection.

## Key finding that shapes the contract (CONFIRMED)
`pInsertRegistrationDetails` takes only 8 parameters: TenantNo, TenantBranchNo, UserNo, SubjectEntity (JSON), BillingEntity (JSON), Flag, SubjectBillNumber, UserContextJson. It builds the string IDs itself: 'TNT'+TenantNo, 'TNB'+TenantBranchNo, 'USR'+UserNo (pInsertRegistrationDetails.sql:28-30). So the service passes numeric tenant, branch and user taken from the token; the client never supplies them. It then calls the subject, order and bill procedures in sequence with no transaction, and parses prices straight from BillingEntity (OPENJSON, :649-740). Therefore the service must (a) build both JSON documents itself on the server from validated DTOs and server-computed prices, and (b) wrap the call in one transaction (approval and test required). Slice one uses only the cash path: the bill procedure runs when PaymentType is 'Cash' or empty (:1083-1100); 'Ins' (insurance) is out of scope.

## Endpoints (PROPOSED)
Base path `/api/v1`. All require a valid JWT. Errors use RFC 9457 problem details with a correlation id; no patient data in error text.

| Method and path | Purpose | Permission (name proposed; legacy rule UNKNOWN) |
|---|---|---|
| POST `/registrations` | Register patient, visit, order, bill | registration.create |
| GET `/registrations/{subjectEncounterNo}` | Registration confirmation summary | registration.read |
| POST `/registrations/duplicate-check` | URN/ID, lab ID and ABHA checks | registration.duplicate-check |
| GET `/registrations/services` | Orderable services with server prices | registration.create |

### POST /registrations
Headers: `Authorization: Bearer ...`, `Idempotency-Key: <uuid>` (required).
Request body (no tenant, branch, user, price total, bill number, ID or barcode fields):
```
patient: { existingSubjectNo?, title, firstName, middleName?, lastName, gender, dob? | age+ageType,
           mobile?, email?, identifiers: [{ type, value }], address?{...}, nationality? }
visit:   { encounterType, referringClientNo?, doctorNo?, visitPurposeCode?, roomDetails?, hospitalDepartment? }
services:[{ serviceNo, quantity, isStat? }]
payment: { mode: "Cash", amount, reference? }
discount?: { type, value, reasonCode?, approvedByUserNo? }
```
Server-derived: tenant, branch, user (token); service rate, amount and net per line, gross, net, due and round-off (price list; source UNKNOWN, see Blockers); SubjectID, EncounterID, bill number and visit number (existing ID generator inside the procedures).
Response 201: `{ subjectEncounterNo, subjectId, encounterId, billNo, netAmount, paidAmount, dueAmount, barcodeStatus }` (no demographics echoed).
Status codes: 400 malformed; 401 no/invalid token; 403 missing permission or branch not allowed; 409 duplicate (body names the existing registration reference only; code from the legacy URN validation, below); 422 validation errors; 200 with the original body when the same Idempotency-Key is replayed; 409 `idempotency-key-reuse` if the key is reused with a different body; 500 generic, no internals.

### Duplicate-check outcomes (CONFIRMED, from pGetURNIDValidation_101)
Evaluated in this order for (URNIDCode, URNID, tenant): 2 = another visit within 24 h and config `24hrsrestictvisit` on; 3 = visit between 6 and 24 h ago and config `OnedayRestrictReason` present; 4 = visit within 6 h and `OnedayRestrictReason` present; 1 = another active subject (different SubjectNo) with the same type and value in the tenant; 0 = no duplicate. The comparison is by tenant (TenantNo); `IsTenantBasedPNO` blanks the branch variable, which the checked queries do not use. Matching is exact on the stored strings; no normalization (case, spaces) is done. Lab ID and ABHA checks use `pGetLabIDValidation_101` and `pCheckABHANumberExists_101` (bodies not yet read: UNKNOWN). The legacy UI calls these separately; the new service enforces them inside POST /registrations and also exposes the pre-check.

## Validation rules
CONFIRMED limits from the procedure parameters (the DTO must not accept more than the procedure can hold): FirstName up to 1000, MiddleName and LastName up to 500, Gender 20, Title 8, Age int, AgeType 10, mobile 100, EmailID 50 (note: Subject.EmailID column is also nvarchar(50)), URNID 100, address lines 400, city/state/country 100, nationality 15, BillNo 35 (table). Full field-level list in dto-field-mapping.md.
PROPOSED rules (each needs your confirmation; legacy equivalents not found): title/name/gender required; dob or age required; at least one service; quantity >= 1; payment amount >= 0 and <= net; discount within allowed range; encounter type from the master list.
Legacy conditional rules driven by tenant config (for example IsRegistrationBarcode, IsTenantBasedPNO, URNNoasPatientID, 24hrsrestictvisit) are server-side configuration, not request fields.

## Contract changes required by the pricing discovery (APPROVED by user; Step 5 code does not have them yet and is not to be changed until executable work is authorized)
- `services[]` needs `serviceType` (ANA, GRP or PRO) beside `serviceNo`; the price procedure is keyed by both.
- `visit` needs the referral type (client, doctor or none) and `referringClientNo` is the customer number that drives price list selection; an optional `priceListNo` is allowed but validated server-side against the lists the procedure would allow.
- The server calls `pGetRegistrationServiceDetails` per service, rejects services with no result (inactive or no price list), and enforces the group/profile overlap rule.
- Bill-level discount and cash round-off rules are not yet documented (see registration-contract.md pricing section).

## Blockers for this contract
0. (Price source now located; the remaining pricing blockers are the browser-side gross/discount/round-off rules and the approval rule for bill-level discount.)
1. Price source (superseded by the section above): how ServiceNo and PriceListNo resolve to rate, tax and discount rules is not yet located; `ServiceTable.sql` (user-defined type) exists but the resolving procedure is unread. Until found, `/registrations/services` and server pricing cannot be specified.
2. `Flag` parameter values (RegistrationFlag, SubjectBillNumber meaning) are not documented: UNKNOWN.
3. Exact JSON key names of SubjectEntity.Demographics/Identification/Communication/Insurance/Referral/Assessment/MaternalInfo/ClinicalHistory and BillingEntity (ServiceEntity, PaymentEntity, Discount, Gross) are partially seen; the complete key list needs one more read before DTOs are final.
4. Legacy permission rules and the global filters' effect.
5. Test database name for contract tests.

## Out of scope for slice one
Insurance ('Ins') path, prior-request authorizations, HL7/Riayati/NABIDH queue rows beyond what the existing procedures write, maternal-info and clinical-history extras unless approved, bill print/receipt, edit/cancel of a registration.
