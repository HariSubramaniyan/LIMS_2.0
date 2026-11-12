namespace Registration.Application;

/// <summary>
/// Length limits use the smallest size in the legacy chain: DTO limit = min(table-variable column inside
/// pInsertRegistrationDetails, subject procedure parameter, Subject column) (docs/dto-field-mapping.md).
/// Required-field and range rules are proposals pending approval. The server is authoritative.
/// Not supported yet, and rejected rather than guessed: quantity above 1, bill-level discount, payment
/// reference (their legacy rules are not traced).
/// </summary>
public static class RegisterPatientValidator
{
    public const int MaxIdempotencyKeyLength = 100;
    private static readonly string[] ServiceTypes = ["ANA", "GRP", "PRO"];

    public static IReadOnlyDictionary<string, string[]> Validate(RegisterPatientRequest? request, DateOnly today)
    {
        var errors = new Dictionary<string, List<string>>();

        void Add(string field, string message)
        {
            if (!errors.TryGetValue(field, out var list))
            {
                list = [];
                errors[field] = list;
            }
            list.Add(message);
        }

        void Required(string field, string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) Add(field, "required");
            else if (value.Length > max) Add(field, $"max length {max}");
        }

        void Optional(string field, string? value, int max)
        {
            if (value is not null && value.Length > max) Add(field, $"max length {max}");
        }

        if (request is null || request.Patient is null || request.Visit is null || request.Payment is null || request.Services is null)
        {
            Add("request", "patient, visit, services and payment are required");
            return Freeze(errors);
        }

        var p = request.Patient;
        Required("patient.title", p.Title, 8);
        Required("patient.firstName", p.FirstName, 150);
        Optional("patient.middleName", p.MiddleName, 150);
        Required("patient.lastName", p.LastName, 150);
        Required("patient.gender", p.Gender, 20);
        Optional("patient.mobile", p.Mobile, 20);
        Optional("patient.email", p.Email, 50);
        Optional("patient.nationality", p.Nationality, 15);

        if (p.ExistingSubjectNo is <= 0) Add("patient.existingSubjectNo", "must be positive");

        if (p.Dob is null && p.Age is null) Add("patient.dob", "date of birth or age is required");
        if (p.Dob is { } dob && dob > today) Add("patient.dob", "cannot be in the future");
        if (p.Age is < 0) Add("patient.age", "cannot be negative");
        if (p.Age is not null && string.IsNullOrWhiteSpace(p.AgeType)) Add("patient.ageType", "required with age");
        Optional("patient.ageType", p.AgeType, 10);

        if (p.Identifiers is null || p.Identifiers.Count == 0)
        {
            Add("patient.identifiers", "at least one identifier is required");
        }
        else
        {
            for (var i = 0; i < p.Identifiers.Count; i++)
            {
                var id = p.Identifiers[i];
                if (id is null) { Add($"patient.identifiers[{i}]", "required"); continue; }
                Required($"patient.identifiers[{i}].type", id.Type, 20);
                Required($"patient.identifiers[{i}].value", id.Value, 40);
            }
        }

        if (p.Address is { } a)
        {
            Optional("patient.address.line1", a.Line1, 250);
            Optional("patient.address.line2", a.Line2, 250);
            Optional("patient.address.area", a.Area, 100);
            Optional("patient.address.city", a.City, 20);
            Optional("patient.address.state", a.State, 20);
            Optional("patient.address.country", a.Country, 20);
            if (a.Pincode is < 0 or > int.MaxValue) Add("patient.address.pincode", "out of range");
        }

        var v = request.Visit;
        // The subject procedure stores EncounterType only when tenant config IsHospitalID = 1; otherwise it
        // is ignored and the column stays NULL (observed in the rollback trial), so it cannot be required.
        Optional("visit.encounterType", v.EncounterType, 50);
        Optional("visit.referralType", v.ReferralType, 20);
        Optional("visit.visitPurposeCode", v.VisitPurposeCode, 10);
        Optional("visit.roomDetails", v.RoomDetails, 50);
        Optional("visit.hospitalDepartment", v.HospitalDepartment, 200);
        if (v.ReferringClientNo is <= 0) Add("visit.referringClientNo", "must be positive");
        if (v.DoctorNo is <= 0) Add("visit.doctorNo", "must be positive");
        if (v.PriceListNo is <= 0) Add("visit.priceListNo", "must be positive");
        // The legacy screen requires a client when the referral type is CLI.
        if (string.Equals(v.ReferralType, "CLI", StringComparison.Ordinal) && v.ReferringClientNo is null)
            Add("visit.referringClientNo", "required for a client referral");

        if (request.Services.Count == 0)
        {
            Add("services", "at least one service is required");
        }
        else
        {
            for (var i = 0; i < request.Services.Count; i++)
            {
                var s = request.Services[i];
                if (s is null) { Add($"services[{i}]", "required"); continue; }
                if (s.ServiceNo <= 0) Add($"services[{i}].serviceNo", "must be positive");
                if (!ServiceTypes.Contains(s.ServiceType)) Add($"services[{i}].serviceType", "must be ANA, GRP or PRO");
                if (s.Quantity != 1) Add($"services[{i}].quantity", "only quantity 1 is supported yet");
            }
            var duplicateLines = request.Services.Where(s => s is not null)
                .GroupBy(s => (s.ServiceType, s.ServiceNo)).Any(g => g.Count() > 1);
            if (duplicateLines) Add("services", "each service can be listed once");
        }

        // Slice one covers the cash path only (docs/api-contract.md).
        if (!string.Equals(request.Payment.Mode, "Cash", StringComparison.Ordinal))
            Add("payment.mode", "only Cash is supported");
        if (request.Payment.Amount < 0) Add("payment.amount", "cannot be negative");
        if (request.Payment.Reference is not null) Add("payment.reference", "not supported yet");

        if (request.Discount is not null) Add("discount", "bill-level discount is not supported yet");

        return Freeze(errors);
    }

    private static IReadOnlyDictionary<string, string[]> Freeze(Dictionary<string, List<string>> errors) =>
        errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
}
