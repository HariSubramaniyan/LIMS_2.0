using System.Globalization;
using System.Text.Json.Nodes;
using Registration.Application;

namespace Registration.Infrastructure;

/// <summary>
/// Builds the SubjectEntity and BillingEntity JSON documents that pInsertRegistrationDetails parses with
/// OPENJSON. Group and key names are the ones read from the procedure (docs/dto-field-mapping.md); null
/// values are omitted so OPENJSON yields NULL as in the legacy payload. Everything the client must not
/// control (tenant, branch, user, rates, totals) comes from the server-side inputs.
/// UNVERIFIED against the legacy browser payload and a running database: date format, the DiscountEntity
/// defaults and Flag handling are chosen conservatively and must be characterised (docs/test-plan.md).
/// </summary>
public static class RegistrationJsonBuilder
{
    public static string SubjectEntity(RegisterPatientRequest request)
    {
        var p = request.Patient;
        var v = request.Visit;
        var id = p.Identifiers[0];

        var root = new JsonObject
        {
            ["Demographics"] = Obj(
                ("Title", p.Title), ("FirstName", p.FirstName), ("MiddleName", p.MiddleName), ("LastName", p.LastName),
                ("Gender", p.Gender),
                // yyyyMMdd converts to datetime regardless of the session DATEFORMAT.
                ("DOB", p.Dob?.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
                ("Age", p.Age), ("AgeType", p.AgeType), ("SubjectNo", p.ExistingSubjectNo)),
            ["Identification"] = Obj(("URNIDType", id.Type), ("URNID", id.Value)),
            ["Communication"] = Obj(
                ("Mobile", p.Mobile), ("Email", p.Email),
                ("Address1", p.Address?.Line1), ("Address2", p.Address?.Line2), ("Area", p.Address?.Area),
                ("Pincode", p.Address?.Pincode), ("City", p.Address?.City), ("State", p.Address?.State),
                ("Country", p.Address?.Country), ("Nationality", p.Nationality)),
            // ClientNo and DoctorNo are NVARCHAR(20) in the procedure: send numbers as strings.
            ["Referral"] = Obj(
                ("ClientNo", v.ReferringClientNo?.ToString(CultureInfo.InvariantCulture)),
                ("DoctorNo", v.DoctorNo?.ToString(CultureInfo.InvariantCulture)),
                ("PrimaryRefferralType", v.ReferralType), ("PriceListNo", v.PriceListNo)),
        };
        Set(root, "EncounterType", v.EncounterType);
        Set(root, "RoomDetails", v.RoomDetails);
        Set(root, "HospitalDepartment", v.HospitalDepartment);
        return root.ToJsonString();
    }

    public static string BillingEntity(RegisterPatientRequest request, PricedOrder pricing)
    {
        var collected = request.Payment.Amount;
        var due = pricing.Net - collected;

        var services = new JsonArray();
        foreach (var line in pricing.Lines)
        {
            var i = line.Info;
            services.Add(Obj(
                ("Amount", line.Amount), ("ServiceAmount", line.Rate), ("ServiceDiscount", Invariant(line.Discount)),
                ("DiscountType", line.DiscountType), ("NetAmount", line.Net),
                ("ServiceID", i.ServiceId), ("ServiceCode", i.ServiceCode), ("ServiceName", i.ServiceName),
                ("ServiceNo", line.ServiceNo), ("ServiceType", line.ServiceType), ("ServiceQuantity", line.Quantity),
                ("NonOrderableGroups", i.NonOrderableGroups), ("GroupContainingAnalytes", i.GroupContainingAnalytes),
                ("AnalyteExistsInGroups", i.AnalyteExistsInGroups),
                ("IsallowzeroBilling", i.IsAllowZeroBilling), ("IsQuantityChange", i.IsQuantityChange),
                ("IsOutsource", i.IsOutsource), ("IsNewBornScreening", i.IsNewBornScreening),
                ("IsMaternalInfo", i.IsMaternalInfo), ("IsFreeService", i.IsFreeService),
                ("IsDiscountable", i.IsDiscountable), ("IsAmountEditable", i.IsAmountEditable),
                ("HasComponents", i.HasComponents), ("IsAuthReq", false),
                ("DepartmentNo", i.DepartmentNo), ("DepartmentName", i.DepartmentName),
                ("CPTCode", i.CptCode), ("LoincCode", i.LoincCode),
                ("STAT", request.Services.First(s => s.ServiceNo == line.ServiceNo && s.ServiceType == line.ServiceType).IsStat),
                ("IsNonInsurance", false), ("OrdersNo", 0), ("SubjectBillDetailsNo", 0),
                ("PriceListNo", i.PriceListNo), ("PriceListID", "PL" + i.PriceListNo.ToString(CultureInfo.InvariantCulture)),
                ("IsPriceListSelected", request.Visit.PriceListNo is not null)));
        }

        var root = new JsonObject
        {
            // Defaults for a bill without a bill-level discount; the legacy browser sends these keys.
            ["DiscountEntity"] = Obj(("DiscountAmountRPercentage", "0"), ("DiscountFlag", "A")),
            ["GrossDetails"] = Obj(
                ("GrossAmount", pricing.Gross), ("DiscountAmount", pricing.Discount), ("NetAmount", pricing.Net),
                ("RoundOff", pricing.RoundOff), ("CollectedAmount", collected), ("DueAmount", due),
                ("PaymentType", "Cash")),
            ["PaymentEntity"] = new JsonArray(Obj(
                ("Amount", collected), ("PaymentMode", request.Payment.Mode))),
            ["ServiceEntity"] = services,
        };
        return root.ToJsonString();
    }

    private static string Invariant(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static JsonObject Obj(params (string Key, object? Value)[] fields)
    {
        var o = new JsonObject();
        foreach (var (key, value) in fields) Set(o, key, value);
        return o;
    }

    private static void Set(JsonObject o, string key, object? value)
    {
        if (value is null) return;
        o[key] = value switch
        {
            string s => JsonValue.Create(s),
            bool b => JsonValue.Create(b),
            int n => JsonValue.Create(n),
            long n => JsonValue.Create(n),
            decimal d => JsonValue.Create(d),
            _ => throw new ArgumentException($"Unsupported JSON value type {value.GetType()} for '{key}'."),
        };
    }
}
