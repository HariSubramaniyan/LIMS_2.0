# Legacy behavior and intentional differences

Each row needs your review before implementation.

| Area | Legacy (evidence) | New (proposed) | Status |
|---|---|---|---|
| Tenant/branch | Client overrides it (RegistrationLISDAL.cs :361-379) | Resolved server-side from auth | Intentional difference |
| Atomicity | RegistrationNew: 3 calls + compensating reset; pInsertRegistrationDetails: no transaction found | Single transaction | Intentional difference |
| Price | Client payload trusted (rates, discounts, totals, PriceListNo) | Server recomputes from master data (source not yet located) | Intentional difference |
| Idempotency | None found | Idempotency key | Intentional difference |
| Logging | Request logged with patient data | No patient data in logs | Intentional difference |
| Duplicate checks | Separate lookup endpoints (GetLabIDExists :1289, URNIDExists :1312, ABHANumberExists :1330); not enforced in the SP (Emirates ID check commented out, pInsertRegistrationSubject_101.sql:791) | Enforce server-side at registration | Intentional difference; per-rule extraction pending |
| ID/barcode format | pPatternIDGenerated patterns; config-dependent (IsTenantBasedPNO, URNNoasPatientID); barcode only if IsRegistrationBarcode=1 | Preserve existing patterns | Preserve |
| Generated-ID return | Four IDs returned as one comma-joined string, split by position | Typed result | Intentional difference |
| Authorization | No [Authorize] on the three insert actions; 20/85 and 1/6 methods annotated | Permission-based authorization on every action | Intentional difference; effective legacy behavior UNKNOWN |
| ID counters | PAT/VST/BLL atomic; LINV/BAR/PRN read-then-guarded; BAR hard-codes TNT79; counters consumed on failure | Preserve formats; no hard-coded tenants; document gap behavior | Preserve format / fix hard-code |
| Sample barcode | Separate non-atomic call after bill (ManageSampleBL.cs:783) | Same post-commit step, retryable and idempotent | Open |
| Barcode ordering bug | Read before empty check | Validate first | Fix |
| Notifications | RegistrationLISBL.SendNotificationEditBill (:418); reset calls at :108/:135/:277/:337 | UNKNOWN whether in slice one | Open |
| Bill print/receipt | GetPrintBill (~:144) | Later | Out of slice one |
