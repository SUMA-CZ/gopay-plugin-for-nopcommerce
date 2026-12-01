using System.Net;
using System.Text;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services.Api;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// What leaves the client for the exchange log, the system log and the caller holds no secret (LOG-2),
/// and the customer's contact data are masked in the exchange log (LOG-3)
/// </summary>
[TestFixture]
public class ExchangeRecordingTests : GoPayClientTest
{
    private static readonly string[] _secrets =
    [
        ApiFixtures.CLIENT_SECRET,
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ApiFixtures.CLIENT_ID}:{ApiFixtures.CLIENT_SECRET}")),
        ApiFixtures.PAYMENT_SECRET,
        "ps_4d2f",
        "eyJ"
    ];

    private static readonly string[] _contactData =
        ["john.doe", "@example.com", "John", "Doe", "420123456789", "Testington", "Example st. 10", "10000"];

    [Test]
    public async Task NoSecretReachesTheRecorderWhileTheDebugLogIsOn()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        Respond(HttpStatusCode.OK, "payment-paid");
        Respond(HttpStatusCode.NoContent);
        Respond(HttpStatusCode.OK, "events-page-2");
        var credentials = ApiFixtures.Credentials(recordContent: true);

        await Client.CreatePaymentAsync(credentials, ApiFixtures.PaymentRequest(), 42);
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID, 42);
        await Client.CancelPaymentAsync(credentials, ApiFixtures.PAYMENT_ID, 42);
        await Client.GetEventsAsync(credentials, Start);

        Recorder.Records.Should().HaveCount(5).And.OnlyContain(record => record.RequestContent != null && record.ResponseContent != null);
        ApiFixtures.AccessToken.Should().StartWith("eyJ");
        Recorder.Everything.Should().NotContainAny(_secrets);
        Recorder.Everything.Should().NotContainAny(_contactData);

        //the exchange is still readable
        var tokenExchange = Recorder.Records[0];
        tokenExchange.RequestContent.Should().Contain("Authorization: Basic [removed]").And.Contain("grant_type=client_credentials&scope=payment%3Aread");
        tokenExchange.ResponseContent.Should().Contain("\"access_token\":\"[removed]\"").And.Contain("\"expires_in\":900");
        var createExchange = Recorder.Records[1];
        createExchange.RequestContent.Should().Contain("Authorization: Bearer [removed]")
            .And.Contain("\"order_number\":\"2025010199\"")
            .And.Contain("\"email\":\"j***@e***\"")
            .And.Contain("\"phone_number\":\"***89\"")
            .And.Contain("\"return_url\":\"https://example.com/return\"");
        createExchange.ResponseContent.Should().Contain("\"payment_secret\":\"[removed]\"")
            .And.Contain("\"id\":\"300000001\"")
            .And.Contain("\"gw_url\":\"https://gw.sandbox.gopay.com/gw-ui/rest/v3/bcc50ac120d5af05d076fd5630b29bd6\"")
            .And.Contain("\"first_name\":\"J***\"");
    }

    [Test]
    public async Task NoSecretReachesTheRecorderWhileTheDebugLogIsOff()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        Respond(HttpStatusCode.Unauthorized, "error-401-token");
        Respond(HttpStatusCode.Unauthorized, "error-401");
        var credentials = ApiFixtures.Credentials();

        await Client.CreatePaymentAsync(credentials, ApiFixtures.PaymentRequest(), 42);
        var action = () => Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);
        await action.Should().ThrowAsync<GoPayApiException>();

        Recorder.Records.Should().HaveCount(4).And.OnlyContain(record => record.RequestContent == null && record.ResponseContent == null);
        Recorder.Everything.Should().NotContainAny(_secrets);
        Recorder.Everything.Should().NotContainAny(_contactData);
    }

    [Test]
    public async Task ErrorAnswerThatRepeatsTheRequestIsRedactedInTheRecordAndInTheException()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.BadRequest, $$"""
            {
              "code": 400,
              "error": "BAD_REQUEST",
              "message": "Invalid request parameter",
              "detail": "customer.email john.doe@example.com is not valid; sent with Bearer {{ApiFixtures.AccessToken}}",
              "path": "/eshops/8123456789/payments",
              "timestamp": "2026-05-29T10:30:00Z",
              "request": { "customer": { "email": "john.doe@example.com", "first_name": "John" }, "client_secret": "{{ApiFixtures.CLIENT_SECRET}}" }
            }
            """);

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.ToString().Should().NotContainAny(_secrets);
        exception.GoPayDetails.Should().Be("HTTP 400, BAD_REQUEST, Invalid request parameter, customer.email john.doe@example.com is not valid; sent with Bearer [removed]");

        var record = Recorder.Records.Last();
        record.Error.Should().NotContainAny(_secrets).And.NotContainAny(_contactData);
        record.Error.Should().Contain("\"detail\":\"customer.email j***@e*** is not valid; sent with Bearer [removed]\"");
    }

    [Test]
    public async Task NoSecretIsInWhatTheCallerGets()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        var credentials = ApiFixtures.Credentials(recordContent: true);

        var payment = await Client.CreatePaymentAsync(credentials, ApiFixtures.PaymentRequest());

        Newtonsoft.Json.JsonConvert.SerializeObject(payment).Should().NotContainAny(_secrets);
        credentials.ToString().Should().NotContainAny(_secrets);
    }

    [Test]
    public async Task FailuresWithoutAnAnswerCarryNoSecret()
    {
        RespondToken();
        Http.Respond(request => throw new HttpRequestException($"Request with Authorization: {request.Authorization} failed"));

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(recordContent: true), ApiFixtures.PaymentRequest());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.NoAnswer.Should().BeTrue();
        exception.ToString().Should().NotContainAny(_secrets);
        Recorder.Everything.Should().NotContainAny(_secrets);
    }
}
