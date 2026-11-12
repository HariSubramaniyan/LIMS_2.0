using System.Text.Json.Nodes;
using Registration.Application;
using Registration.Infrastructure;

namespace Registration.Tests;

public class JsonBuilderTests
{
    private static JsonNode Subject(RegisterPatientRequest? r = null) =>
        JsonNode.Parse(RegistrationJsonBuilder.SubjectEntity(r ?? Sample.Request()))!;

    private static JsonNode Billing(RegisterPatientRequest? r = null, PricedOrder? o = null) =>
        JsonNode.Parse(RegistrationJsonBuilder.BillingEntity(r ?? Sample.Request(), o ?? Sample.Order()))!;

    [Fact]
    public void Subject_entity_uses_the_group_and_key_names_the_procedure_reads()
    {
        var s = Subject();
        Assert.Equal("Test", (string?)s["Demographics"]!["FirstName"]);
        Assert.Equal("Patient", (string?)s["Demographics"]!["LastName"]);
        Assert.Equal("PASS", (string?)s["Identification"]!["URNIDType"]);
        Assert.Equal("SYN-0001", (string?)s["Identification"]!["URNID"]);
        Assert.Equal("5550100", (string?)s["Communication"]!["Mobile"]);
        Assert.Equal("OP", (string?)s["EncounterType"]);
    }

    [Fact]
    public void Date_of_birth_is_sent_in_the_locale_independent_yyyymmdd_form()
    {
        Assert.Equal("19900101", (string?)Subject()["Demographics"]!["DOB"]);
    }

    [Fact]
    public void Null_values_are_omitted()
    {
        var communication = Subject()["Communication"]!.AsObject();
        Assert.False(communication.ContainsKey("Email"));
        Assert.False(communication.ContainsKey("Address1"));
    }

    [Fact]
    public void Client_and_doctor_numbers_are_sent_as_strings_and_referral_type_is_carried()
    {
        var request = Sample.Request() with
        {
            Visit = Sample.Request().Visit with { ReferralType = "CLI", ReferringClientNo = 12, DoctorNo = 4, PriceListNo = 9 },
        };
        var referral = Subject(request)["Referral"]!;
        Assert.Equal("12", (string?)referral["ClientNo"]);
        Assert.Equal("4", (string?)referral["DoctorNo"]);
        Assert.Equal("CLI", (string?)referral["PrimaryRefferralType"]);
        Assert.Equal(9, (int?)referral["PriceListNo"]);
    }

    [Fact]
    public void Existing_patient_number_is_passed_in_the_demographics_group()
    {
        var request = Sample.Request(p => p with { ExistingSubjectNo = 77 });
        Assert.Equal(77L, (long?)Subject(request)["Demographics"]!["SubjectNo"]);
    }

    [Fact]
    public void Subject_entity_never_contains_tenant_branch_or_user_keys()
    {
        var json = RegistrationJsonBuilder.SubjectEntity(Sample.Request());
        Assert.DoesNotContain("Tenant", json);
        Assert.DoesNotContain("UserNo", json);
        Assert.DoesNotContain("UserID", json);
    }

    [Fact]
    public void Billing_totals_come_from_the_server_pricing()
    {
        var b = Billing(o: Sample.Order(rate: 100m, net: 90m));
        var gross = b["GrossDetails"]!;
        Assert.Equal(100m, (decimal?)gross["GrossAmount"]);
        Assert.Equal(10m, (decimal?)gross["DiscountAmount"]);
        Assert.Equal(90m, (decimal?)gross["NetAmount"]);
        Assert.Equal(0m, (decimal?)gross["RoundOff"]);
        Assert.Equal("Cash", (string?)gross["PaymentType"]);
    }

    [Fact]
    public void Collected_and_due_follow_the_payment_amount()
    {
        var request = Sample.Request(payment: new PaymentDto("Cash", 40m, null));
        var gross = Billing(request, Sample.Order(100m, 100m))["GrossDetails"]!;
        Assert.Equal(40m, (decimal?)gross["CollectedAmount"]);
        Assert.Equal(60m, (decimal?)gross["DueAmount"]);
    }

    [Fact]
    public void Service_line_carries_catalog_data_and_the_requested_stat_flag()
    {
        var request = Sample.Request(services: [new ServiceLineDto(101, "ANA", 1, true)]);
        var line = Billing(request)["ServiceEntity"]![0]!;
        Assert.Equal("ANA101", (string?)line["ServiceID"]);
        Assert.Equal(101, (int?)line["ServiceNo"]);
        Assert.Equal("ANA", (string?)line["ServiceType"]);
        Assert.Equal(1, (int?)line["ServiceQuantity"]);
        Assert.Equal(true, (bool?)line["STAT"]);
        Assert.Equal("PL9", (string?)line["PriceListID"]);
    }

    [Fact]
    public void Payment_entity_is_cash_with_the_collected_amount()
    {
        var payment = Billing(Sample.Request(payment: new PaymentDto("Cash", 25m, null)))["PaymentEntity"]![0]!;
        Assert.Equal(25m, (decimal?)payment["Amount"]);
        Assert.Equal("Cash", (string?)payment["PaymentMode"]);
    }
}

public class PriceCalculatorTests
{
    [Fact]
    public void Totals_sum_amounts_and_nets_and_derive_the_discount()
    {
        var order = PriceCalculator.Totals([Sample.Line(100m, 90m, 10m), Sample.Line(50m, 50m)]);
        Assert.Equal(150m, order.Gross);
        Assert.Equal(140m, order.Net);
        Assert.Equal(10m, order.Discount);
        Assert.Equal(0m, order.RoundOff);
    }

    [Fact]
    public void Totals_of_no_lines_are_zero()
    {
        var order = PriceCalculator.Totals([]);
        Assert.Equal(0m, order.Gross);
        Assert.Equal(0m, order.Net);
    }
}

public class LegacyIdTests
{
    [Fact]
    public void Connection_string_is_required_not_defaulted()
    {
        // SqlOptions.ConnectionString is a required member: it cannot be constructed without one.
        var options = new SqlOptions { ConnectionString = "x" };
        Assert.Equal(30, options.CommandTimeoutSeconds);
    }
}
