# Registration service architecture (DRAFT for approval)

Status: design only. No code, no database connection. Facts are labeled CONFIRMED (read in Product or the schema export), DECIDED (user decision), PROPOSED (my design, needs approval) or UNKNOWN.

## Decided constraints
- Stack: Angular (latest stable), ASP.NET Core .NET 10, SQL Server, Redis. DECIDED.
- Reuse the existing database tables and stored procedures; no new tables or changes without approval. DECIDED.
- Auth: ASP.NET Core OAuth 2.0 / JWT bearer, role and permission authorization, extensible to OIDC later; no external identity provider now. DECIDED.
- Broker undecided; stay event-driven and broker-agnostic. DECIDED.
- Product is read-only; test/local SQL Server only, never production. DECIDED.

## Service boundary (PROPOSED)
One Registration service. It owns: patient (Subject), visit (SubjectEncounter), order (OrderSet/Orders/Orderlist), bill (SubjectBill/SubjectBillDetails/BillPayments/SubjectDues), identifiers, post-commit barcode request. It does not own: samples after registration, results, insurance submission, integrations (HL7/Riayati/NABIDH) beyond publishing events.

Layers (dependencies point inward):
1. Domain: registration rules, value objects (TenantContext, Money, PatientIdentifier), no framework.
2. Application: `RegisterPatient` command, duplicate check query, price calculation, idempotency, authorization policy checks, event contracts.
3. Infrastructure: SQL Server adapter (calls the existing procedures), Redis master-data cache, audit writer, token validation.
4. API: versioned REST, DTO validation, problem-details errors.

## Request flow (PROPOSED)
1. JWT validated; tenant, branch, user and permissions resolved from the token and a server-side lookup. The client sends none of them (the legacy DAL accepts client tenant/branch, RegistrationLISDAL.cs:361-379; we do not).
2. Idempotency key checked.
3. Validate payload; resolve services and prices on the server (price-list source UNKNOWN, blocker).
4. Duplicate checks enforced server-side (rules to be extracted from the lookups; legacy only exposes them as separate UI calls).
5. One ADO.NET transaction wraps the existing procedures: subject/encounter (`pInsertRegistrationSubject_101`), order (`pInsertRegistrationOrder_101`), bill (`pInsertRegistrationBill_101`). Needs approval and a test, because the procedures have no transaction of their own and write step markers to SinglePageRegistration*LogDetails.
6. Commit, then publish `RegistrationCompleted` and request barcode generation (legacy: separate call `ManageSampleBL.GeneratePrePrintbarcode`, ManageSampleBL.cs:783, only when config IsRegistrationBarcode=1).

Open risk for step 5 (UNKNOWN until tested on the test database): whether the procedures behave correctly inside an outer transaction (for example autonomous log writes, NOLOCK reads, ID counters consumed on rollback do roll back inside an outer transaction, which would change gap behavior versus legacy).

## Tenant and authorization (PROPOSED)
- Claims: user number, tenant number, branch number in the token; string forms (TenantID/TenantBranchID, "TNT"+n / "TNB"+n in legacy) derived server-side from the numeric ones. Whether that derivation matches all legacy rows is UNKNOWN (TenantBranches holds TenantBranchesID).
- Policies: `registration.create`, `registration.read`, `registration.duplicate-check` (names proposed; legacy permission rules UNKNOWN).
- Branch rule: a user may register only for branches in their server-side branch list; mismatched request branch yields 403.

## Events (broker-agnostic, PROPOSED)
Where asynchronous events are needed, behind an `IEventPublisher` port with an outbox-style in-process implementation for now (no broker dependency):
- `RegistrationCompleted` (after commit): notifications, EMR/HL7 queue rows, TAT, barcode printing.
- `PatientDemographicsUpdated`, `BillCreated`.
Legacy writes some consumers' rows inside the procedures (HL7/Riayati/NABIDH queues, TAT, EMR queue); those stay as is until each is separately approved. An outbox table would be a new table: NOT proposed without approval.

## Redis
1. Idempotency keys (DECIDED by user, rules in decisions.md #20): reserve before the SQL transaction, complete after commit, fail closed when Redis is unavailable.
2. Read-mostly master data (PROPOSED, needs approval): service lists, price lists, config values, key = tenant:branch:type:version, invalidated on master-data change or short TTL.
Never for registration data or ID counters. Correctness test: no cross-tenant hits; the idempotency key is scoped by tenant and user.

## Audit and errors (PROPOSED)
Reuse `pInsertAuditTrail` (body not yet read) for audit; no patient data in logs; structured problem-details errors with correlation id.

## Cross-references
Deck alignment: domain service named Registration, start modular not distributed, OAuth/OIDC with RBAC/ABAC, tenant-aware authorization, immutable audit, idempotency/retry (slides 8, 18, 21, 23). PostgreSQL in the deck is overridden by the SQL Server decision.
