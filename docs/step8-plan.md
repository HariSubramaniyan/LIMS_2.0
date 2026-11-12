# Step 8: Angular UI and backend integration

## Status (written, not yet built or run on the Angular side)
- Approvals given: the Angular download (npm, project `web/registration-ui`, Angular 22.2.x, 292 packages installed, 0 vulnerabilities reported). Plan decisions 2 to 4 (dev token issuer, live seed data, Redis server) are NOT answered; the plan default applies: mocked end-to-end tests only.
- 8a backend (done, 83 unit tests pass): `GET /api/v1/services?search=` wraps `pGetServicesAutoComplete` (consumable results are dropped because the price procedure has no branch for them; search text 2 to 80 characters; at most 30 matches) and `POST /api/v1/registrations/price-preview` wraps the pricing adapter. Both need the create permission and a tenant from the token. `SqlServiceCatalog` has not been run against the database.
- 8b dev token issuer (built, approved by you): see the section below.
- 8c Angular page (written): `web/registration-ui/src/app`: `api/registration-api.ts` (typed client), `auth/auth.ts` (in-memory token store and interceptor), `registration/registration-page.*` (patient, visit, service search with debounce, server-priced table, cash payment, duplicate warning, confirmation, error summary), dev proxy `proxy.conf.json` forwarding `/api` to `http://localhost:5080` (assumed port, to be confirmed).
- 8d tests (written): `registration-page.spec.ts` (14 cases against a mocked API), `registration-api.spec.ts` (headers, token, error mapping), `app.spec.ts`. Not yet run.

## Results of the approved commands (run in `web/registration-ui`)
- `npm run build`: succeeded, initial bundle 295 kB raw (77.6 kB transfer), output in `dist/` (build output, not source).
- `npm test -- --watch=false`: first run 20 of 21 passed; the failing case was my own `app.spec.ts`, which never triggered the first navigation, so no heading rendered. Fixed in the test (it now navigates, and a second case checks that unknown addresses return to the root). Second run: 3 files, 22 of 22 tests passed (Vitest 5.1, jsdom).
- Not covered by these runs: a real browser, the dev proxy, the real API, accessibility checks, and the visual layout (the page was only seen as markup).

## Behaviour of the page worth reviewing
- The browser sends only contract fields. No tenant, branch, user, rate, total, bill number, patient ID or barcode (a test checks the serialised request).
- Idempotency key: one per logical submission. Reused when the same body is retried after an unknown outcome (no response, 5xx); replaced when the body changes or after a definite refusal (409, 422, 403).
- Duplicate check on leaving the ID number is advisory; the server enforces it again.
- Slice limits: quantity 1 per service, no bill-level discount, cash only, client and doctor referral and price list selection not yet in the UI (no lookup endpoints), group and profile services priced with a null service ID (UNVERIFIED for overlap data).

## Still to decide or do
1. Approve running `npm run build` and `npm test` for the Angular project (local, no network).
2. Dev token issuer, live seed data and a Redis server or dev in-memory store, for a live end-to-end run.
3. Confirm the API port for the proxy.
4. Read-only trial of `SqlServiceCatalog` through the trial harness (needs your approval).

## 8b Development token issuer (built and tested)
- `tools/Registration.DevTokens` (separate console tool, not referenced by the API, not to be deployed): `new-key` prints a random 32-byte base64 key; `issue --tenant N --branch N --user N [--minutes M] [--permissions a,b]` prints a signed token. It reads the key from `REGISTRATION_DEV_SIGNING_KEY` (no key in source), refuses unless `DOTNET_ENVIRONMENT` or `ASPNETCORE_ENVIRONMENT` is `Development`, allows at most 120 minutes (default 30), accepts only the two known permissions, and writes nothing to disk.
- API (`Registration.Api/DevAuth.cs`, `Program.cs`): when `Auth:DevSigningKey` is set the API validates tokens with that key (HS256 only, issuer `registration-dev`, audience `registration-api`, 30-second skew). A key set in any environment other than Development stops startup. Without a key the API still requires the real `Auth:Authority` and `Auth:Audience`.
- Angular (`auth/dev-token-panel.ts`): in development builds only, a panel to paste the token. It is held in memory (never localStorage or sessionStorage) and attached to `/api/` calls. It is a stand-in until the real OAuth 2.0 login exists.
- Verified: 16 new .NET tests (token signed by the tool validates under the API's rules and maps to the tenant context and permissions; wrong key, expired token, outside Development, missing or weak key, bad numbers and unknown permissions all refuse; constants match between tool and API). 3 new Angular tests. Totals: 99 .NET tests and 25 Angular tests pass; the Angular build succeeds. A manual run confirmed the refusals and one token's claims (tenant 2, branch 2, user 2, both permissions, 5-minute lifetime).
- Not verified: the running API accepting such a token (API not started), and the browser panel. A live run still needs seed data and Redis (or a development in-memory store).

## 8e Live-run readiness
- Dev in-memory idempotency backend: done (decisions #34). Run instructions: `docs/dev-run.md`.
- Still missing for a live run: committed synthetic seed data in `LIMS` with a cleanup script (needs your explicit approval; it writes to your database), and confirming the API port (assumed 5080).
- Totals now: 111 .NET tests and 25 Angular tests pass.

## 8f Live test results (see decisions.md #36)
- The service search is a prefix search (the legacy LIKE 'text%' behaviour): "Hemoglobin" finds nothing because the service name starts with "Synthetic"; searching by code (SYNA3) or by the start of the name works. The page shows no "no matches" message yet.
- Group and profile services, client and doctor referral, price list selection, patient search, barcodes and bill print were not exercised (not in this slice or not seeded).
- Still unverified: Redis, mid-procedure failure rollback in a live call, ID concurrency, and the real OAuth login.
