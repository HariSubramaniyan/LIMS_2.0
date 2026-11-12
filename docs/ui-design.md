# Angular registration UI design (Step 4 DRAFT for approval)

Design only. No Angular project, no code. Labels: CONFIRMED (read in legacy screen/Product), PROPOSED (my design), UNKNOWN.
Fields come from the approved API contract (api-contract.md, dto-field-mapping.md). Framework: Angular latest stable, standalone components, typed reactive forms, signals for state (PROPOSED).

## Scope of the screen
One "New registration" page for the cash registration slice. Not in this page: insurance, maternal info, patient assessment (vitals), OCR/document upload, volunteer/camp/B2B variants, queue/appointment, edit/cancel, bill print.

## Page structure (PROPOSED)
1. Patient: search existing patient (by name, mobile, ID) or enter new. Fields: title, first name, middle name, last name, gender, date of birth or age with unit, mobile, email, ID type and number, address (line 1, line 2, area, city, state, country, pincode), nationality.
2. Visit: encounter type, referring client, doctor, visit purpose, room and department (shown only when the server says the tenant uses them).
3. Services: search and add services, quantity, STAT flag; the table shows server-priced rate, discount and net per line.
4. Payment and discount: payment mode (Cash only in slice one), amount received, discount type and value with reason, summary of gross, discount, net, paid and due.
5. Confirmation: after success show registration reference, bill number and barcode status; "Register another".

## Behavior
- The client sends only the contract fields. It never sends or edits tenant, branch, user, rates, totals, IDs or barcodes.
- Prices: the page asks the server to price the selected services (`/registrations/services` and a pricing preview) and displays results; totals are always server values. Blocked until the price source is known (see Blockers).
- Duplicate check: on leaving the ID field the page calls the pre-check endpoint and shows the legacy outcomes: 1 = another patient with this ID exists (offer "open existing patient"), 2/3/4 = recent visit within the restriction window (message and block or warn depending on tenant config, rule UNKNOWN for warn versus block). The server enforces them again on submit.
- Submit: disables the button, generates one Idempotency-Key per attempt set, reuses it on retry after a timeout or network error, and shows the stored result if the server replays it.
- Errors: 422 shows field-level messages from the problem-details body; 403 shows "not allowed for this branch"; 409 duplicate shows a link to the existing registration; 5xx shows a generic message with the correlation id, no patient data.
- Session: OAuth 2.0/JWT bearer via an HTTP interceptor; refresh handling depends on the token design (UNKNOWN); tenant and branch name shown read-only from token claims.
- Unsaved-changes guard and a "clear all" action.
- Accessibility and quality: labels tied to inputs, keyboard-complete flow, error summary focus, responsive down to tablet width; date fields use the user's locale and send ISO dates.

## Validation (client side is convenience only; the server is authoritative)
Same limits as the DTO: first name 500, middle name 200, last name 500, ID 50, nationality 15, email 50, mobile 100, address lines 400, title 8. Required fields per the contract (proposed): title, first name, last name, gender, date of birth or age, encounter type, at least one service, payment amount between 0 and net.

## Configuration-driven parts (CONFIRMED that the legacy view toggles these by tenant config; mapping to the new API UNKNOWN)
IsEnableHospitalID, IsEnableNIF, IsNeedtoCaptureGuardianID, IsEnableSTAT, IsEnableSubmissionType, IsEnablevipandpatientconsent, IsHiddenIsNonEmirateCheckbox, IsDocRegNoMandatory, IsEnableNewBornScreening, IsEnableMaternalInfo, IsCGHSPrice, IsBarcodeApplyAll. The new page receives a server "registration form config" (visible and required fields) so no tenant logic lives in the browser. Slice one implements: STAT, hospital/department, guardian ID (if config says), VIP/consent flag only if confirmed. The rest are deferred.

## Component outline (PROPOSED, no files created)
`registration-page` (container), `patient-section`, `visit-section`, `service-picker`, `billing-panel`, `confirmation-panel`, `registration-api.service`, `duplicate-check.service`, `auth.interceptor`, `idempotency.service`, `form-config.service`. State kept in the page; no global store needed for one screen.

## Blockers
1. Price source: rate, discount and price-list selection. The legacy page makes PriceListNo a required field chosen on screen; how the price is looked up on service selection is not located (GetServiceItemDetails returns group/profile components, not prices). Pricing panel is a placeholder until found.
2. Form-config endpoint source: which tenant config keys drive which fields.
3. Legacy permission and menu rules (DB-driven menu) not known.
4. Duplicate outcomes 2/3/4: warn or block per tenant is not confirmed.
5. Test database name for end-to-end tests.
