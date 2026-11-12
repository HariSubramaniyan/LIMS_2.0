namespace Registration.Application;

// Request shape follows docs/api-contract.md. There is deliberately no tenant, branch, user,
// rate, total, bill number, identifier or barcode field: those are server-derived.

public sealed record IdentifierDto(string Type, string Value);

public sealed record AddressDto(
    string? Line1, string? Line2, string? Area, string? City, string? State, string? Country, long? Pincode);

public sealed record PatientDto(
    long? ExistingSubjectNo,
    string Title,
    string FirstName,
    string? MiddleName,
    string LastName,
    string Gender,
    DateOnly? Dob,
    int? Age,
    string? AgeType,
    string? Mobile,
    string? Email,
    IReadOnlyList<IdentifierDto> Identifiers,
    AddressDto? Address,
    string? Nationality);

public sealed record VisitDto(
    string? EncounterType,
    string? ReferralType,
    int? ReferringClientNo,
    int? DoctorNo,
    int? PriceListNo,
    string? VisitPurposeCode,
    string? RoomDetails,
    string? HospitalDepartment);

public sealed record ServiceLineDto(int ServiceNo, string ServiceType, int Quantity, bool IsStat);

public sealed record PaymentDto(string Mode, decimal Amount, string? Reference);

public sealed record DiscountDto(string Type, decimal Value, string? ReasonCode, int? ApprovedByUserNo);

public sealed record RegisterPatientRequest(
    PatientDto Patient,
    VisitDto Visit,
    IReadOnlyList<ServiceLineDto> Services,
    PaymentDto Payment,
    DiscountDto? Discount);

public sealed record RegistrationResponse(
    long SubjectEncounterNo,
    string SubjectId,
    string EncounterId,
    string BillNo,
    decimal NetAmount,
    decimal PaidAmount,
    decimal DueAmount,
    string BarcodeStatus);

public sealed record DuplicateCheckRequest(string IdentifierType, string IdentifierValue, long? ExistingSubjectNo);

public sealed record DuplicateCheckResponse(int Outcome, string Meaning);
