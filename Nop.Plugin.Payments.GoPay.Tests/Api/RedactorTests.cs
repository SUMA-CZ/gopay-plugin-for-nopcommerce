using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Payments.GoPay.Services.Api;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// The one place of redaction (LOG-2, LOG-3): secrets are removed, customer contact data are masked, the rest stays readable
/// </summary>
[TestFixture]
public class RedactorTests
{
    private const string BASIC = "MTIzNDU2Nzg5MDpjc180ZjlhMmI3ZTZkOGMxYTNlNWI5ZDJmN2M4YTRlNmIxZA==";

    private static readonly string[] _contactData =
        ["john.doe", "@example.com", "John", "Doe", "420123456789", "Testington", "Example st. 10", "Example+st", "10000"];

    private static IEnumerable<TestCaseData> Samples()
    {
        static TestCaseData Sample(string name, string content) => new TestCaseData(content).SetArgDisplayNames(name);

        yield return Sample("token", ApiFixtures.Read("token"));
        yield return Sample("new payment", ApiFixtures.Read("payment-created"));
        yield return Sample("paid payment", ApiFixtures.Read("payment-paid"));
        yield return Sample("error", ApiFixtures.Read("error-401"));
        yield return Sample("events", ApiFixtures.Read("events-page-1"));
        yield return Sample("payment request", Newtonsoft.Json.JsonConvert.SerializeObject(ApiFixtures.PaymentRequest()));
        yield return Sample("form", $"grant_type=client_credentials&scope=payment%3Aread%20payment%3Awrite&client_secret={ApiFixtures.CLIENT_SECRET}");
        yield return Sample("token request with headers",
            $"POST {ApiFixtures.TEST_URL}/oauth2/token\nAuthorization: Basic {BASIC}\nAccept: application/json\n\ngrant_type=client_credentials&scope=payment%3Aread");
        yield return Sample("headers only",
            $"GET {ApiFixtures.TEST_URL}/payments/300000001\r\nAuthorization: Bearer {ApiFixtures.AccessToken}\r\nAccept: application/json");
        yield return Sample("answer with headers", $"HTTP 201 Created\nContent-Type: application/json\n\n{ApiFixtures.Read("payment-created")}");
        yield return Sample("cut JSON", ApiFixtures.Read("payment-created")[..^10]);
        yield return Sample("form with a customer",
            $"email=john.doe%40example.com&first_name=John&last_name=Doe&phone_number=%2B420123456789&city=Testington&street=Example+st.+10&postal_code=10000&payment_secret={ApiFixtures.PAYMENT_SECRET}");
        yield return Sample("sentence",
            $"The customer john.doe@example.com (+420123456789) paid with {ApiFixtures.PAYMENT_SECRET}; token {ApiFixtures.AccessToken}");
    }

    [TestCaseSource(nameof(Samples))]
    public void NoSecretAndNoContactDataIsLeft(string content)
    {
        var redacted = GoPayRedactor.Redact(content);

        redacted.Should().NotContainAny(ApiFixtures.CLIENT_SECRET, ApiFixtures.PAYMENT_SECRET, ApiFixtures.AccessToken, BASIC, "eyJ", "ps_4d2f", "cs_4f9a");
        redacted.Should().NotContainAny(_contactData);
    }

    [TestCaseSource(nameof(Samples))]
    public void RedactingTwiceChangesNothing(string content)
    {
        var redacted = GoPayRedactor.Redact(content);

        GoPayRedactor.Redact(redacted).Should().Be(redacted);
    }

    [Test]
    public void SecretsOfJsonAreRemovedAndTheRestIsKept()
    {
        var redacted = JObject.Parse(GoPayRedactor.Redact(ApiFixtures.Read("token")));

        redacted.Value<string>("access_token").Should().Be("[removed]");
        redacted.Value<string>("token_type").Should().Be("bearer");
        redacted.Value<string>("scope").Should().Be(GoPayDefaults.Scopes);
        redacted.Value<int>("expires_in").Should().Be(900);
    }

    [Test]
    public void ContactDataOfAPaymentAreMaskedAndTheRestIsKept()
    {
        var redacted = JObject.Parse(GoPayRedactor.Redact(ApiFixtures.Read("payment-paid")));

        redacted.Value<string>("payment_secret").Should().Be("[removed]");
        var customer = (JObject)redacted["customer"];
        customer.Value<string>("email").Should().Be("j***@e***");
        customer.Value<string>("first_name").Should().Be("J***");
        customer.Value<string>("last_name").Should().Be("D***");
        customer.Value<string>("phone_number").Should().Be("***89");
        customer.Value<string>("city").Should().Be("T***");
        customer.Value<string>("street").Should().Be("E***");
        customer.Value<string>("postal_code").Should().Be("1***");
        customer.Value<string>("country_code").Should().Be("CZE");

        //what identifies the payment stays readable
        redacted.Value<string>("id").Should().Be("300000001");
        redacted.Value<string>("order_number").Should().Be("2025010199");
        redacted.Value<string>("state").Should().Be("PAID");
        redacted.Value<long>("amount").Should().Be(100);
        redacted.Value<string>("gw_url").Should().Be("https://gw.sandbox.gopay.com/gw-ui/rest/v3/bcc50ac120d5af05d076fd5630b29bd6");
        redacted.SelectToken("charge.payment_instrument.details.masked_pan").Value<string>().Should().Be("406821******1234");
        redacted.SelectToken("charge.payment_instrument.details.fingerprint").Value<string>().Should().Be("73c8d0a48d91def89761...");
    }

    [Test]
    public void ValuesAreNotRewritten()
    {
        var redacted = GoPayRedactor.Redact("{\"occurred_at\":\"2026-07-08T12:04:39.123Z\",\"amount\":100,\"rate\":1.50,\"note\":null,\"postal_code\":10000}");

        redacted.Should().Be("{\"occurred_at\":\"2026-07-08T12:04:39.123Z\",\"amount\":100,\"rate\":1.50,\"note\":null,\"postal_code\":\"1***\"}");
    }

    [Test]
    public void SecretsAreRemovedWhateverTheCaseOfTheNameAndTheKindOfTheValue()
    {
        var redacted = GoPayRedactor.Redact("{\"Access_Token\":{\"value\":\"abc\"},\"CLIENT_SECRET\":12345,\"nested\":[{\"payment_secret\":\"x\"}],\"Authorization\":\"Basic abc\"}");

        redacted.Should().Be("{\"Access_Token\":\"[removed]\",\"CLIENT_SECRET\":\"[removed]\",\"nested\":[{\"payment_secret\":\"[removed]\"}],\"Authorization\":\"[removed]\"}");
    }

    [Test]
    public void AuthorizationHeaderIsRemovedAndTheOtherHeadersAreKept()
    {
        var redacted = GoPayRedactor.Redact(
            $"POST {ApiFixtures.TEST_URL}/oauth2/token\nAuthorization: Basic {BASIC}\nAccept: application/json\nUser-Agent: nopCommerce-5.00.1 Payments.GoPay-0.1.0\n\ngrant_type=client_credentials&scope=payment%3Aread");

        redacted.Should().Be(
            $"POST {ApiFixtures.TEST_URL}/oauth2/token\nAuthorization: Basic [removed]\nAccept: application/json\nUser-Agent: nopCommerce-5.00.1 Payments.GoPay-0.1.0\n\ngrant_type=client_credentials&scope=payment%3Aread");
    }

    [Test]
    public void HeadersFollowedByJsonAreBothRedacted()
    {
        var redacted = GoPayRedactor.Redact($"HTTP 200 OK\r\nSet-Cookie: session=abc123\r\nContent-Type: application/json\r\n\r\n{ApiFixtures.Read("token")}");

        redacted.Should().Be("HTTP 200 OK\r\nSet-Cookie: [removed]\r\nContent-Type: application/json\r\n\r\n" +
            $"{{\"token_type\":\"bearer\",\"access_token\":\"[removed]\",\"scope\":\"{GoPayDefaults.Scopes}\",\"expires_in\":900}}");
    }

    [Test]
    public void BrokenJsonIsRedactedAsText()
    {
        var redacted = GoPayRedactor.Redact($"{{\"email\": \"john.doe@example.com\", \"payment_secret\" : \"{ApiFixtures.PAYMENT_SECRET}\", \"access_token\":\"{ApiFixtures.AccessToken[..40]}");

        redacted.Should().Be("{\"email\": \"j***@e***\", \"payment_secret\" : \"[removed]\", \"access_token\":\"[removed]\"");
    }

    [Test]
    public void SecretsAndContactDataInsideATextAreFound()
    {
        var redacted = GoPayRedactor.Redact(
            $"{{\"detail\":\"customer john.doe@example.com, phone +420123456789, secret {ApiFixtures.CLIENT_SECRET}, token {ApiFixtures.AccessToken}, header Bearer abc123def456ghi789\"}}");

        redacted.Should().Be("{\"detail\":\"customer j***@e***, phone ***89, secret [removed], token [removed], header Bearer [removed]\"}");
    }

    [Test]
    public void ClientSecretOfTheSandboxFormIsFoundInsideAText()
    {
        //the sandbox issues "cs_" and 8 characters, not the 32 of the documentation
        GoPayRedactor.RemoveSecrets("Basic authentication failed for 1234567890:cs_Ab3dEf9h").Should().Be("Basic authentication failed for 1234567890:[removed]");
    }

    [Test]
    public void OrdinaryTextIsLeftAlone()
    {
        const string text = "Basic authentication is required; the order 2025010199 of 100 CZK was created on 2026-07-08T12:04:39+02:00 for cs_test";

        GoPayRedactor.Redact(text).Should().Be(text);
        GoPayRedactor.RemoveSecrets(text).Should().Be(text);
    }

    [Test]
    public void LargeContentIsRedactedInTime()
    {
        var blob = $"{new string('a', 500_000)} eyJ{new string('b', 500_000)} {string.Concat(Enumerable.Repeat("x.y-", 100_000))}";
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var text = GoPayRedactor.Redact($"<html>{blob}</html>");
        var json = GoPayRedactor.Redact($"{{\"image\":\"{blob}\",\"email\":\"john.doe@example.com\"}}");

        text.Should().Be($"<html>{blob}</html>");
        json.Should().Be($"{{\"image\":\"{blob}\",\"email\":\"j***@e***\"}}");
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(2));
    }

    [TestCase(null)]
    [TestCase("")]
    public void NothingStaysNothing(string content)
    {
        GoPayRedactor.Redact(content).Should().Be(content);
        GoPayRedactor.RemoveSecrets(content).Should().Be(content);
    }

    [Test]
    public void RemovingSecretsFromAMessageKeepsContactData()
    {
        var text = GoPayRedactor.RemoveSecrets($"customer john.doe@example.com sent client_secret={ApiFixtures.CLIENT_SECRET} and {ApiFixtures.PAYMENT_SECRET}");

        text.Should().Be("customer john.doe@example.com sent client_secret=[removed] and [removed]");
    }
}
