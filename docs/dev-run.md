# Running the registration service and page locally (development only)

Nothing here is started or committed yet. Every value below is a placeholder you set yourself in your own shell; no secret belongs in a file.

## What a live run needs
1. **Data in LIMS.** The local `LIMS` database is empty. A registration needs synthetic master data (tenant, branch, user, department, one analyte, one default price list with a price, pattern counters, currency). The rollback-only trial seeds these in a transaction and discards them; a live run needs them committed. This writes to `LIMS` and needs your explicit approval together with a cleanup script. Not done.
2. **A signing key** for development tokens: `dotnet run --project src/Registration.DevTokens -- new-key`.
3. **Idempotency:** no Redis server exists, so the API uses the development in-memory store (`Idempotency:Backend=InMemory`, Development only, keys lost on restart, not shared between instances). Production must use Redis.
4. **Event publishing** is still a placeholder: each registration logs one "event not published" error. This is expected until the eventing step.

## Seed and cleanup scripts (seed RUN; cleanup not run)
- Seed committed in the local LIMS database: SYNDEV tenant number 1002, branch number 1002, user number 1002; synthetic services 1002 (SYNA1, 100.00), 1003 (SYNA2, 250.00), 1004 (SYNA3, 75.50). Use these numbers for tokens.
- `sql/seed-dev.sql` COMMITS one synthetic tenant (code SYNDEV) with one branch, user and department, three analytes (SYNA1 100.00, SYNA2 250.00, SYNA3 75.50) in one default price list, PAT/VST/TK/BLL counters (prefixes SP, SV, ST, SB) and a currency row. It refuses to run unless the database is LIMS on LocalDB, Subject is empty and SYNDEV does not exist, verifies the row counts before committing, and prints the tenant, branch and user numbers to use for the token.
- `sql/cleanup-dev.sql` finds SYNDEV and removes its rows from the 74 listed tables (the seeded ones plus the 68 tables the registration procedures write), always filtered by that tenant number. Dry run by default: `-v Execute=0` only counts; `-v Execute=1` deletes, verifies and commits; the variable is mandatory.
- Both need `sqlcmd -I`. Both were only parse-checked (`SET PARSEONLY ON`, nothing executed); the database was confirmed still empty afterwards.

## Environment for the API (Development)
```
DOTNET_ENVIRONMENT=Development            (also ASPNETCORE_ENVIRONMENT=Development)
ASPNETCORE_URLS=http://localhost:5080     (matches web/registration-ui/proxy.conf.json)
Auth__DevSigningKey=<key from new-key>
ConnectionStrings__Registration=Data Source=(localdb)\MSSQLLocalDB;Initial Catalog=LIMS;Integrated Security=True;Encrypt=False
Idempotency__Backend=InMemory
```
Start: `dotnet run --project src/Registration.Api`.

## Token for the page
With the same key in `REGISTRATION_DEV_SIGNING_KEY` and `DOTNET_ENVIRONMENT=Development`:
`dotnet run --project src/Registration.DevTokens -- issue --tenant <TenantNo> --branch <BranchNo> --user <UserNo>`
Use the tenant, branch and user numbers that exist in the seeded data. Paste the printed token into the page's development panel.

## Page
`cd web/registration-ui && npm start` (dev server with the `/api` proxy), then open the printed address.

## Safety notes
- The API refuses to start with `Auth:DevSigningKey` or `Idempotency:Backend=InMemory` outside Development.
- Tokens last 30 minutes by default (120 at most) and only carry the two registration permissions.
- Live registrations will write real rows to the `LIMS` database. Use only synthetic patients, and remove them with the cleanup script when finished.

## After the live test (cleanup was run)
- All SYNDEV rows were removed from the 23 tables that held them. Two system-versioned history tables still hold synthetic copies: 3 rows for the deleted analytes and 1 for the deleted price list. Seeding again is blocked only by the SYNDEV tenant check, which now passes; the seed would create a new tenant with higher numbers and add more history rows when cleaned up again.
- Decision: you chose to leave the four history rows. Removing them would need turning system versioning off and on again for `Analyte` and `PriceList` (an ALTER TABLE), which has not been approved.

## Current database state (kept by your choice)
- SYNDEV tenant 2002 (branch 2002, user 2002; services 2002 to 2004) and 37 synthetic patients with their bills and orders from the concurrency run are still in the local LIMS database. Cleanup is available (`sql/cleanup-dev.sql`, dry run first). The concurrency harness will refuse to run again while Subject has rows; the seed refuses while the SYNDEV tenant exists.

## Version control
- `D:\LIMS\LIMS_2.0egistration-module` is its own git repository (branch `main`, created at your request). Product and the REA repository are separate and were not touched. `.gitignore` excludes build output, `node_modules`, `dist`, `.angular`, signing keys, tokens and `.env` files. The first commit holds 101 files; a scan for tokens, passwords and keys found nothing. No remote is configured and nothing was pushed.
