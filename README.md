# Registration Module (isolated rebuild workspace)

Status: Phase 1, documentation only. No executable code yet.

## Scope
Registration vertical slice only: patient/subject, encounter/visit, order with requested tests/services, bill link, identifier/barcode generation, duplicate checks.
Out of scope: sample receiving, result entry, approval, dispatch, insurance submission, broad reporting.

## Evidence source
Only `D:\LIMS\Git\Product` (read-only). Nothing in that repository is modified by this work.
Key legacy entry points (see docs/registration-contract.md for detail):
- `CareData.App.Service\RegistrationNew\RegistrationNewController.cs`
- `CareData.App.Service\PatientRegistration\PatientRegistrationController.cs`
- `DataModel_LIS\Procedures\PatientRegistration\pInsertRegistrationDetails.sql`
- `DataModel_LIS\Procedures\Common\pPatternIDGenerated.sql`

## Rules
- No secrets, connection strings, or patient data in this folder. Config uses placeholders.
- Synthetic data only, in local/test environments. Never production.
- Tenant and branch are resolved server-side; browser-supplied identifiers are never trusted.
- Unknowns are marked UNKNOWN, never guessed.
- Each step stops for review before the next begins.

## Approved decisions
Reuse the existing SQL Server tables and stored procedures (no new schema/tables, no table changes without approval); broker undecided (stay broker-agnostic); ASP.NET Core OAuth 2.0/JWT with role and permission authorization (no external IdP now); existing test SQL Server only, never production. Stack: Angular latest, .NET 10, SQL Server, Redis. Details in docs/registration-contract.md.

## Open decisions (blocking code)
See "Unknowns" in docs/registration-contract.md. Notably: target stack, canonical flow, and table schemas absent from Product.
