# Legacy registration screen vs slice one

Source: `CareDataApp/CareDataApp/PatientRegistration/Views/PatientRegistration.html` (282,132 characters, 174 distinct model bindings, 80 click handlers) and `Controller/PatientRegistrationController.js` (SaveRegistration at ~:9930). Read-only. The related RegistrationNew screens (RegistrationNewController.js 1.6 MB, B2B, MIV, DMS variants) were not reviewed in depth.

| Legacy area (bindings found) | Slice one | Notes |
|---|---|---|
| Identification: URNIDType, URNID, StatID, NIF, ExternalID, ExternalVisitID, Consent, ISVIP, Global, Facility | Keep: ID type and value; NIF, consent, VIP only if config and rule confirmed | Duplicate check input |
| Demographics: Title, FirstName, MiddleName, LastName, Gender, DOB, Age, AgeType, GuardianID, IsNonEmirates | Keep (guardian ID, non-Emirates by config) | |
| Communication: Mobile, Email, Address1/2, Area, City, State, Country, Pincode, Nationality, SecondaryEmail | Keep; secondary email deferred | |
| Visit: EncounterType, HospitalDepartment, RoomDetails, Remarks, CompanyName, OrganisationName, SokId | Keep encounter type, department, room; organisation and company deferred | |
| Referral: PrimaryRefferralType, Doctor, Client, RiderID | Keep client and doctor selection; rider deferred | Doctor add-on popup (objReferralMaster) deferred |
| Insurance: Receiver, Payer, Network, MemberID, PolicyNumber, CardExpiryDate, CoPayment, CoPercent, EligibleAmount, VisitPurposeCode, Diagnosis, SubmissionType | Out of scope (insurance) | VisitPurposeCode is marked required in legacy; revisit with insurance |
| Payment: mode, CashTendered, Amount, Change, BankName, ExpiryDate, TransactionNo, ReferenceNo, CardType, CardCategory, OnlineType | Keep cash only (amount, tendered, change); other modes deferred | Bill procedure accepts all; scope decision needed |
| Discount: DiscountType, ApprovedBy, DiscountFlag, Discount, DiscountRemarks | Keep, subject to approval rule (UNKNOWN) | |
| PriceListNo (required), CGHS price list | Deferred until price source known | |
| Patient assessment (vitals, history), maternal info, new-born screening | Deferred | Required-field marks exist in legacy when shown |
| OCR/UID documents, webcam, card reader, bulk TRF upload, multiple email/UID | Deferred | |
| Old record view, mobile patient search, patient merge | Patient search in slice one; merge deferred | |
| Barcode: IsBarcodeApplyAll, barcode print popup | Barcode request after commit; printing UI deferred | |

Legacy behavior to keep or review (CONFIRMED): the page is mostly toggled by tenant config flags (see ui-design.md); price list is chosen on screen and sent from the browser; totals are computed in the browser and sent in the BillingEntity JSON (matches the server-side finding in api-contract.md). Intentional difference: totals and rates are computed on the server.
