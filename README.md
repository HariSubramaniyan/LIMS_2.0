# LIMS 2.0: Registration module

Registration vertical slice (patient, visit, order, bill, IDs, duplicate checks) rebuilt on the existing SQL Server tables and stored procedures. .NET 10 API, Angular 22 page, SQL Server (local `LIMS` database), Redis for idempotency (a development in-memory store stands in until a Redis server exists).

Status and decisions: `docs/decisions.md`. Known open defect: concurrent requests for one new patient create duplicates (`docs/concurrency-plan.md`).

## Folder map
```
LIMS.Registration.sln          open this in Visual Studio 2022
.vscode/                        VS Code: launch.json (F5), tasks.json, settings, recommended extensions
global.json                     pins the .NET 10 SDK
src/                            production code (dependencies point inward)
  Registration.Domain/            TenantContext
  Registration.Application/       handler, validator, ports, pricing totals (no database or web code)
  Registration.Infrastructure/    SQL adapters, JSON builder, idempotency stores (Redis, in-memory)
  Registration.Api/               ASP.NET Core API, controllers, auth, Registration.Api.http (hand-made requests)
tests/
  Registration.Tests/             111 unit tests (no database, no network)
tools/                           development-only helpers, never deployed
  Registration.DevTokens/         prints short-lived development tokens
  Registration.Trial/             database trials (rollback-only by default; "concurrency" mode commits)
web/registration-ui/            Angular page (own package.json, 26 tests)
sql/                            seed and cleanup scripts for synthetic data, trial scripts
scripts/                        PowerShell helpers: dev-setup, run-api, run-ui, new-token, run-tests
docs/                           findings, contracts, plans, decisions, run guide
config/                         configuration template (placeholders only)
```
Where to look when something breaks:
| Symptom | Start here |
|---|---|
| Wrong status code or error shape | `src/Registration.Api/*Controller.cs` (error mapping), `Program.cs` (startup rules) |
| A rule rejects input | `src/Registration.Application/RegisterPatientValidator.cs` |
| Flow order (duplicate, pricing, store, key) | `src/Registration.Application/RegisterPatientHandler.cs` |
| Wrong data written or read | `src/Registration.Infrastructure/Sql*.cs`, `RegistrationJsonBuilder.cs` |
| Idempotency or replay behaviour | `KeyValueIdempotencyStore.cs`, `InMemoryIdempotencyKeyValue.cs` |
| Token or permission problems | `src/Registration.Api/ClaimsCurrentUser.cs`, `DevAuth.cs`, `tools/Registration.DevTokens/` |
| The page | `web/registration-ui/src/app/registration/`, `api/registration-api.ts` |

## First-time setup (once)
Needs: .NET 10 SDK, Node 22 with npm, SQL Server LocalDB with the `LIMS` database.
```powershell
.\scripts\dev-setup.ps1
```
It checks the SDK, creates a random development signing key and stores it in your user secrets (outside the repository, never printed), then restores NuGet and npm packages. It does not touch the database.

## Debug in Visual Studio 2022
1. Open `LIMS.Registration.sln`.
2. Set `Registration.Api` as the startup project; the `Registration.Api` profile uses `http://localhost:5080`, Development, and the in-memory idempotency store. Press F5. The development key comes from your user secrets.
3. Hand-made requests: open `src/Registration.Api/Registration.Api.http`, paste a token (below), and send. Set breakpoints in the handler, validator or SQL adapters.
4. Unit tests: Test Explorer (they need no database). Trials: set `Registration.Trial` as startup project (rollback-only profile).
5. The Angular page is not part of the solution; open `web/registration-ui` in VS Code (or run `scripts\run-ui.ps1`).

## Debug in VS Code
Open the repository root folder and install the recommended extensions (C# Dev Kit, Angular Language Service, REST Client, SQL Server).
- F5, ".NET: Registration.Api" runs and debugs the API. ".NET: Attach to process" attaches to a running one.
- F5, "API + UI (debug both)" also starts `npm start` and opens Edge on http://localhost:4200 with source maps.
- Terminal, Run Task: `build: solution`, `test: dotnet`, `ui: serve`, `ui: test`, `ui: build`.
- `src/Registration.Api/Registration.Api.http` works with the REST Client extension.

## Run without an IDE
```powershell
.\scripts\run-api.ps1            # API on http://localhost:5080
.\scripts\run-ui.ps1             # page on http://localhost:4200 (proxies /api to 5080)
.\scripts\new-token.ps1 -Tenant 2002 -Branch 2002 -User 2002    # prints a development token
.\scripts\run-tests.ps1          # all unit tests, no database
```
Paste the token into the page's "Development sign-in" panel (development builds only; it is kept in memory).

## Data you need for a live run
The local `LIMS` database has no master data. `sql/seed-dev.sql` commits one synthetic tenant (code `SYNDEV`) with three services; `sql/cleanup-dev.sql` removes it (dry run first, `-v Execute=0`). Both write to your database: read `docs/dev-run.md` first and run them yourself or ask for them to be run. Use the tenant, branch and user numbers the seed prints for the token.

## Rules that apply to everything here
- Synthetic data only; never production. The legacy repository (`D:\LIMS\Git\Product`) is read-only evidence.
- No secrets, tokens, keys or real connection strings in the repository: the signing key lives in user secrets, connection strings come from configuration or environment.
- No new tables, columns or schema changes without approval. Unknowns are marked UNKNOWN, never guessed.
- Tenant, branch and user always come from the validated token, never from the request body.

## Troubleshooting
| Problem | Likely cause |
|---|---|
| API will not start: `Auth:DevSigningKey` or `Auth:Authority` message | Run `scripts\dev-setup.ps1`; outside Development a development key is refused on purpose |
| 401 from every call | Missing, expired (30 minutes) or wrongly signed token: make a new one with `scripts\new-token.ps1` |
| 403 | Token lacks the permission, or has no tenant, branch or user claim |
| 503 `dependency-unavailable` | Redis backend selected and unreachable; use `Idempotency__Backend=InMemory` in Development |
| Page shows nothing after reload | The token is in memory only: paste it again |
| `sqlcmd` says QUOTED_IDENTIFIER | Add `-I` to the command |
| Build picks the wrong SDK | `global.json` pins .NET 10; install it or check `dotnet --list-sdks` |
