using Registration.Application;

namespace Registration.Tests;

public class ValidatorTests
{
    [Fact]
    public void Valid_request_has_no_errors()
    {
        Assert.Empty(RegisterPatientValidator.Validate(Sample.Request(), Sample.Today));
    }

    [Fact]
    public void Null_request_is_rejected()
    {
        Assert.Contains("request", RegisterPatientValidator.Validate(null, Sample.Today).Keys);
    }

    [Theory]
    [InlineData(150, true)]
    [InlineData(151, false)]
    public void First_name_limit_is_the_smallest_size_in_the_legacy_chain(int length, bool valid)
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { FirstName = new string('a', length) }), Sample.Today);
        Assert.Equal(valid, !errors.ContainsKey("patient.firstName"));
    }

    [Theory]
    [InlineData(150, true)]
    [InlineData(151, false)]
    public void Middle_name_limit_is_150(int length, bool valid)
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { MiddleName = new string('a', length) }), Sample.Today);
        Assert.Equal(valid, !errors.ContainsKey("patient.middleName"));
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public void Identifier_value_limit_is_40(int length, bool valid)
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Identifiers = [new IdentifierDto("PASS", new string('1', length))] }), Sample.Today);
        Assert.Equal(valid, !errors.ContainsKey("patient.identifiers[0].value"));
    }

    [Theory]
    [InlineData(15, true)]
    [InlineData(16, false)]
    public void Nationality_limit_is_15(int length, bool valid)
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Nationality = new string('x', length) }), Sample.Today);
        Assert.Equal(valid, !errors.ContainsKey("patient.nationality"));
    }

    [Fact]
    public void Missing_name_gender_and_title_are_reported()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Title = "", FirstName = " ", LastName = "", Gender = "" }), Sample.Today);
        Assert.Contains("patient.title", errors.Keys);
        Assert.Contains("patient.firstName", errors.Keys);
        Assert.Contains("patient.lastName", errors.Keys);
        Assert.Contains("patient.gender", errors.Keys);
    }

    [Fact]
    public void Date_of_birth_or_age_is_required()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Dob = null, Age = null }), Sample.Today);
        Assert.Contains("patient.dob", errors.Keys);
    }

    [Fact]
    public void Future_date_of_birth_is_rejected()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Dob = Sample.Today.AddDays(1) }), Sample.Today);
        Assert.Contains("patient.dob", errors.Keys);
    }

    [Fact]
    public void Age_requires_an_age_unit()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Dob = null, Age = 30, AgeType = null }), Sample.Today);
        Assert.Contains("patient.ageType", errors.Keys);
    }

    [Fact]
    public void At_least_one_identifier_is_required()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Identifiers = [] }), Sample.Today);
        Assert.Contains("patient.identifiers", errors.Keys);
    }

    [Fact]
    public void At_least_one_service_is_required()
    {
        var errors = RegisterPatientValidator.Validate(Sample.Request(services: []), Sample.Today);
        Assert.Contains("services", errors.Keys);
    }

    [Fact]
    public void Only_quantity_one_is_supported_yet()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(services: [new ServiceLineDto(101, "ANA", 0, false)]), Sample.Today);
        Assert.Contains("services[0].quantity", errors.Keys);
    }

    [Fact]
    public void Only_cash_payment_is_supported()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(payment: new PaymentDto("Card", 10m, null)), Sample.Today);
        Assert.Contains("payment.mode", errors.Keys);
    }

    [Fact]
    public void Negative_payment_amount_is_rejected()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(payment: new PaymentDto("Cash", -1m, null)), Sample.Today);
        Assert.Contains("payment.amount", errors.Keys);
    }

    [Fact]
    public void Quantity_above_one_is_rejected_until_its_legacy_rule_is_verified()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(services: [new ServiceLineDto(101, "ANA", 2, false)]), Sample.Today);
        Assert.Contains("services[0].quantity", errors.Keys);
    }

    [Theory]
    [InlineData("ANA", true)]
    [InlineData("GRP", true)]
    [InlineData("PRO", true)]
    [InlineData("TST", false)]
    [InlineData("", false)]
    public void Service_type_must_be_ana_grp_or_pro(string type, bool valid)
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(services: [new ServiceLineDto(101, type, 1, false)]), Sample.Today);
        Assert.Equal(valid, !errors.ContainsKey("services[0].serviceType"));
    }

    [Fact]
    public void The_same_service_cannot_be_listed_twice()
    {
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(services: [new ServiceLineDto(101, "ANA", 1, false), new ServiceLineDto(101, "ANA", 1, true)]),
            Sample.Today);
        Assert.Contains("services", errors.Keys);
    }

    [Fact]
    public void Client_referral_requires_a_client()
    {
        var request = Sample.Request() with { Visit = Sample.Request().Visit with { ReferralType = "CLI" } };
        Assert.Contains("visit.referringClientNo", RegisterPatientValidator.Validate(request, Sample.Today).Keys);

        var withClient = request with { Visit = request.Visit with { ReferringClientNo = 12 } };
        Assert.DoesNotContain("visit.referringClientNo", RegisterPatientValidator.Validate(withClient, Sample.Today).Keys);
    }

    [Fact]
    public void Bill_level_discount_and_payment_reference_are_rejected_until_supported()
    {
        var request = Sample.Request(payment: new PaymentDto("Cash", 10m, "ref")) with
        {
            Discount = new DiscountDto("A", 5m, null, null),
        };
        var errors = RegisterPatientValidator.Validate(request, Sample.Today);
        Assert.Contains("discount", errors.Keys);
        Assert.Contains("payment.reference", errors.Keys);
    }

    [Fact]
    public void Address_limits_follow_the_narrow_legacy_columns()
    {
        var address = new AddressDto(null, null, null, new string('c', 21), null, null, null);
        var errors = RegisterPatientValidator.Validate(
            Sample.Request(p => p with { Address = address }), Sample.Today);
        Assert.Contains("patient.address.city", errors.Keys);
    }
}
