using System.Net;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// Creating, reading and cancelling a payment against recorded answers; errors, time limit, renewal of the token after a 401
/// </summary>
[TestFixture]
public class PaymentCallsTests : GoPayClientTest
{
    private static string Bearer => $"Bearer {ApiFixtures.AccessToken}";

    #region Create

    [Test]
    public async Task CreateSendsThePaymentAndReturnsTheNewOne()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");

        var payment = await Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest(), 42);

        Http.Requests.Should().HaveCount(2);
        var request = Http.Requests[1];
        request.Method.Should().Be("POST");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/eshops/{ApiFixtures.GO_ID}/payments");
        request.Authorization.Should().Be(Bearer);
        request.ContentType.Should().Be("application/json");
        request.UserAgent.Should().Be(GoPayDefaults.UserAgent);
        JToken.DeepEquals(JObject.Parse(request.Body), JObject.Parse("""
            {
              "amount": 100,
              "currency": "CZK",
              "order_number": "2025010199",
              "order_description": "Test order",
              "customer": {
                "email": "john.doe@example.com",
                "first_name": "John",
                "last_name": "Doe",
                "phone_number": "+420123456789",
                "city": "Testington",
                "street": "Example st. 10",
                "postal_code": "10000",
                "country_code": "CZE"
              },
              "callback": {
                "return_url": "https://example.com/return",
                "notification_url": "https://example.com/notify"
              }
            }
            """)).Should().BeTrue(request.Body);

        payment.Id.Should().Be(ApiFixtures.PAYMENT_ID);
        payment.OrderNumber.Should().Be("2025010199");
        payment.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        payment.Amount.Should().Be(100);
        payment.Currency.Should().Be("CZK");
        payment.GatewayUrl.Should().Be("https://gw.sandbox.gopay.com/gw-ui/rest/v3/bcc50ac120d5af05d076fd5630b29bd6");
        payment.Charge.Should().BeNull();
    }

    [Test]
    public async Task CreateLeavesOutWhatHasNoValue()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        var request = ApiFixtures.PaymentRequest();
        request.OrderDescription = null;
        request.Customer.PhoneNumber = null;
        request.Callback.NotificationUrl = null;

        await Client.CreatePaymentAsync(ApiFixtures.Credentials(), request);

        var sent = JObject.Parse(Http.Requests[1].Body);
        sent.ContainsKey("order_description").Should().BeFalse();
        ((JObject)sent["customer"]).ContainsKey("phone_number").Should().BeFalse();
        ((JObject)sent["callback"]).ContainsKey("notification_url").Should().BeFalse("GoPay refuses an empty notification address; without one it uses the address set for the eshop");
        ((JObject)sent["callback"]).ContainsKey("return_url").Should().BeTrue();
    }

    [Test]
    public async Task PaymentSecretStaysInTheClient()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");

        var payment = await Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest());

        payment.Json.Should().NotContain("payment_secret").And.NotContain(ApiFixtures.PAYMENT_SECRET);
        Newtonsoft.Json.JsonConvert.SerializeObject(payment).Should().NotContain(ApiFixtures.PAYMENT_SECRET);

        //the rest of GoPay's answer is kept as it came
        var expected = JObject.Parse(ApiFixtures.Read("payment-created"));
        expected.Remove("payment_secret");
        JToken.DeepEquals(JObject.Parse(payment.Json), expected).Should().BeTrue(payment.Json);
    }

    [TestCase(HttpStatusCode.BadRequest, "error-400", "BAD_REQUEST", "Amount must be positive or zero", "amount: Amount must be positive or zero")]
    [TestCase(HttpStatusCode.BadRequest, "error-400-currency", "BAD_REQUEST", "Unsupported currency", "currency: Unsupported currency")]
    [TestCase(HttpStatusCode.Forbidden, "error-403", "FORBIDDEN", "Operation not allowed", "return_url must be HTTPS")]
    [TestCase(HttpStatusCode.Conflict, "error-409-create", "CONFLICT", "Operation not allowed in the current state", "the payment cannot be created now")]
    [TestCase(HttpStatusCode.InternalServerError, "error-500", "INTERNAL_SERVER_ERROR", "Internal server error", "unexpected condition")]
    public async Task CreateRefusedByGoPayCarriesGoPaysAnswer(HttpStatusCode statusCode, string fixture, string error, string message, string detail)
    {
        RespondToken();
        Respond(statusCode, fixture);

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest(), 42);

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be((int)statusCode);
        exception.Error.Should().Be(error);
        exception.GoPayMessage.Should().Be(message);
        exception.Detail.Should().Be(detail);
        exception.Path.Should().Be($"/eshops/{ApiFixtures.GO_ID}/payments");
        exception.NoAnswer.Should().BeFalse();
        exception.CredentialsRejected.Should().BeFalse();
        exception.GoPayDetails.Should().Be($"HTTP {(int)statusCode}, {error}, {message}, {detail}");
        exception.Message.Should().Be($"GoPay answered HTTP {(int)statusCode} to POST /eshops/{ApiFixtures.GO_ID}/payments: {error}, {message}, {detail}");
        Http.Requests.Should().HaveCount(2, "only a 401 is tried again");

        //the failure is recorded with GoPay's answer in full, also while the debug log is off
        var record = Recorder.Records.Last();
        record.StatusCode.Should().Be((int)statusCode);
        record.OrderId.Should().Be(42);
        JToken.DeepEquals(JObject.Parse(record.Error), JObject.Parse(ApiFixtures.Read(fixture))).Should().BeTrue(record.Error);
        record.RequestContent.Should().BeNull();
        record.ResponseContent.Should().BeNull();
    }

    [Test]
    public async Task CallThatTakesTooLongIsGivenUp()
    {
        using var goPay = new HeldHttpMessageHandler();
        TokenCache.Set(ApiFixtures.Credentials(), new AccessToken { Token = ApiFixtures.AccessToken, ExpiresIn = 900, ObtainedOnUtc = Start });
        var client = CreateClient(goPay);
        client.Timeout = TimeSpan.FromMilliseconds(100);

        var action = () => client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest(), 42);

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.NoAnswer.Should().BeTrue();
        exception.StatusCode.Should().BeNull();
        exception.Message.Should().Be($"GoPay did not answer POST /eshops/{ApiFixtures.GO_ID}/payments within 0.1 seconds");
        exception.GoPayDetails.Should().Be(exception.Message);
        goPay.RequestCount.Should().Be(1, "a call without an answer is not repeated: GoPay may have created the payment");

        var record = Recorder.Records.Should().ContainSingle().Subject;
        record.StatusCode.Should().BeNull();
        record.Error.Should().Be(exception.Message);
        record.OrderId.Should().Be(42);
    }

    [Test]
    public void TimeLimitOfACallIsTheDocumentedConstant()
    {
        new ExposedClient().Limit.Should().Be(GoPayDefaults.RequestTimeout).And.Be(TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task GoPayThatCannotBeReachedIsAFailureWithoutAnAnswer()
    {
        RespondToken();
        Http.Respond(_ => throw new HttpRequestException("Connection refused (gw.sandbox.gopay.com:443)"));

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.NoAnswer.Should().BeTrue();
        exception.Message.Should().Be($"GoPay could not be reached for POST /eshops/{ApiFixtures.GO_ID}/payments: Connection refused (gw.sandbox.gopay.com:443)");
        exception.InnerException.Should().BeOfType<HttpRequestException>();
        Recorder.Records.Last().Error.Should().Be(exception.Message);
    }

    [Test]
    public async Task ErrorAnswerThatIsNotGoPaysJsonIsStillAFailureWithItsStatus()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.BadGateway, "<html><body>502 Bad Gateway</body></html>");

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(502);
        exception.Error.Should().BeNull();
        exception.GoPayDetails.Should().Be("HTTP 502");
        Recorder.Records.Last().Error.Should().Be("<html><body>502 Bad Gateway</body></html>");
    }

    [Test]
    public async Task ErrorAnswerWithValuesOfAnotherKindIsStillRead()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.BadRequest, "{\"code\":\"four hundred\",\"error\":\"BAD_REQUEST\",\"message\":\"Invalid request parameter\",\"detail\":null,\"hint\":{\"field\":\"amount\"}}");

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(400);
        exception.Error.Should().Be("BAD_REQUEST");
        exception.GoPayDetails.Should().Be("HTTP 400, BAD_REQUEST, Invalid request parameter");
    }

    [TestCase("")]
    [TestCase("<html>ok</html>")]
    [TestCase("[]")]
    [TestCase("{\"state\":\"CREATED\"}")]
    [TestCase("{\"id\":\"300000001\",\"amount\":\"a lot\"}")]
    public async Task SuccessAnswerThatCannotBeReadIsAFailure(string content)
    {
        RespondToken();
        Http.Respond(HttpStatusCode.Created, content);

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(201);
        exception.Message.Should().StartWith($"GoPay's answer to POST /eshops/{ApiFixtures.GO_ID}/payments (HTTP 201) could not be read");
    }

    [Test]
    public async Task NothingIsSentWithoutAPayment()
    {
        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), null);

        await action.Should().ThrowAsync<GoPayApiException>();
        Http.Requests.Should().BeEmpty();
    }

    #endregion

    #region Read

    [Test]
    public async Task ReadReturnsThePaidPaymentWithItsCharge()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "payment-paid");

        var payment = await Client.GetPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID, 42);

        var request = Http.Requests[1];
        request.Method.Should().Be("GET");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/payments/{ApiFixtures.PAYMENT_ID}");
        request.Authorization.Should().Be(Bearer);
        request.Body.Should().BeNull();

        payment.Id.Should().Be(ApiFixtures.PAYMENT_ID);
        payment.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        payment.Amount.Should().Be(100);
        payment.Currency.Should().Be("CZK");
        payment.OrderNumber.Should().Be("2025010199");
        payment.Charge.Id.Should().Be("9123456789");
        payment.Charge.State.Should().Be("SUCCEEDED");
        payment.Charge.Failed.Should().BeFalse();
        payment.Charge.FailReason.Should().BeNull();
        payment.Charge.PaymentInstrument.PaymentInstrument.Should().Be("PAYMENT_CARD");
        payment.Json.Should().Contain("406821******1234").And.NotContain("payment_secret");
    }

    [Test]
    public async Task ReadReturnsTheFailedChargeWithItsReason()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "payment-charge-failed");

        var payment = await Client.GetPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID);

        payment.State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        payment.Charge.Failed.Should().BeTrue();
        payment.Charge.FailReason.Should().Be("Issuer declined the authorisation");
    }

    [Test]
    public async Task ReadOfAPaymentCancelledByTheShopHasNoCharge()
    {
        //recorded after DELETE: the state is the same as after a declined card, only the charge tells them apart
        RespondToken();
        Respond(HttpStatusCode.OK, "payment-canceled");

        var payment = await Client.GetPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID);

        payment.State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        payment.Charge.Should().BeNull();
        payment.Json.Should().NotContain("payment_secret");
    }

    [Test]
    public async Task UnknownStateAndExtraFieldsPassThrough()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "payment-unknown");

        var payment = await Client.GetPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID);

        payment.State.Should().Be("ON_HOLD");
        payment.Charge.State.Should().Be("REVIEWING");
        payment.Charge.Failed.Should().BeFalse();
        payment.Charge.PaymentInstrument.PaymentInstrument.Should().Be("BANK_ACCOUNT");
        payment.Amount.Should().Be(100);

        //what the plugin does not know is kept in the stored answer, unchanged
        var json = JObject.Parse(payment.Json);
        json.Value<int>("amount").Should().Be(100);
        payment.Json.Should().Contain("\"settled_at\":\"2026-07-08T12:04:39.123Z\"").And.Contain("\"risk\":{\"score\":12,\"flags\":[\"new\"]}");
    }

    [Test]
    public async Task PaymentWithOnlyTheRequiredMinimumIsRead()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.OK, "{\"id\":300000001,\"state\":null}");

        var payment = await Client.GetPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID);

        payment.Id.Should().Be(ApiFixtures.PAYMENT_ID);
        payment.State.Should().BeNull();
        payment.Charge.Should().BeNull();
    }

    [Test]
    public async Task ReadOfAnUnknownPaymentIs404()
    {
        RespondToken();
        Respond(HttpStatusCode.NotFound, "error-404");

        var action = () => Client.GetPaymentAsync(ApiFixtures.Credentials(), "999999999999");

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(404);
        exception.GoPayDetails.Should().Be("HTTP 404, NOT_FOUND, Payment not found: 999999999999");
    }

    [Test]
    public async Task PaymentIdentifierIsEscapedInTheAddress()
    {
        RespondToken();
        Respond(HttpStatusCode.NotFound, "error-404");

        var action = () => Client.GetPaymentAsync(ApiFixtures.Credentials(), " 30/00?x=1 ");

        await action.Should().ThrowAsync<GoPayApiException>();
        Http.Requests[1].Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/payments/30%2F00%3Fx%3D1");
    }

    [TestCase(null)]
    [TestCase(" ")]
    public async Task NothingIsAskedWithoutAPaymentIdentifier(string paymentId)
    {
        var read = () => Client.GetPaymentAsync(ApiFixtures.Credentials(), paymentId);
        var cancel = () => Client.CancelPaymentAsync(ApiFixtures.Credentials(), paymentId);

        await read.Should().ThrowAsync<GoPayApiException>();
        await cancel.Should().ThrowAsync<GoPayApiException>();
        Http.Requests.Should().BeEmpty();
    }

    #endregion

    #region Cancel

    [Test]
    public async Task CancelDeletesThePayment()
    {
        RespondToken();
        Respond(HttpStatusCode.NoContent);

        await Client.CancelPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID, 42);

        var request = Http.Requests[1];
        request.Method.Should().Be("DELETE");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/payments/{ApiFixtures.PAYMENT_ID}");
        request.Authorization.Should().Be(Bearer);
        request.Body.Should().BeNull();

        var record = Recorder.Records.Last();
        record.Method.Should().Be("DELETE");
        record.StatusCode.Should().Be(204);
        record.Error.Should().BeNull();
        record.GoPayPaymentId.Should().Be(ApiFixtures.PAYMENT_ID);
        record.OrderId.Should().Be(42);
    }

    [Test]
    public async Task CancelOfAPaymentThatIsNoLongerUntouchedIs409()
    {
        RespondToken();
        Respond(HttpStatusCode.Conflict, "error-409");

        var action = () => Client.CancelPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID);

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(409);
        exception.Error.Should().Be("CONFLICT");
        exception.Path.Should().Be($"/payments/{ApiFixtures.PAYMENT_ID}");
        exception.GoPayDetails.Should().Be("HTTP 409, CONFLICT, Payment can only be canceled in the CREATED state");
    }

    #endregion

    #region Access token in the calls

    [Test]
    public async Task CallsShareOneAccessToken()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        Respond(HttpStatusCode.OK, "payment-paid");
        Respond(HttpStatusCode.NoContent);
        var credentials = ApiFixtures.Credentials();

        await Client.CreatePaymentAsync(credentials, ApiFixtures.PaymentRequest());
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);
        await Client.CancelPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        Http.Requests.Select(request => request.Uri.AbsolutePath.Split('/').Last()).Should().Equal("token", "payments", ApiFixtures.PAYMENT_ID, ApiFixtures.PAYMENT_ID);
    }

    [Test]
    public async Task TokenIsRenewedOnceAfterA401AndTheCallRepeated()
    {
        var newToken = ApiFixtures.Jwt("{\"scope\":\"payment:read payment:write event:read shared:read\"}");
        RespondToken();
        Respond(HttpStatusCode.Unauthorized, "error-401-token");
        Http.Respond(HttpStatusCode.OK, $"{{\"access_token\":\"{newToken}\",\"scope\":\"{GoPayDefaults.Scopes}\",\"expires_in\":900}}");
        Respond(HttpStatusCode.OK, "payment-paid");
        Respond(HttpStatusCode.OK, "payment-paid");
        var credentials = ApiFixtures.Credentials();

        var payment = await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        payment.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        Http.Requests.Select(request => $"{request.Method} {request.Uri.AbsolutePath.Split('/').Last()}")
            .Should().Equal("POST token", $"GET {ApiFixtures.PAYMENT_ID}", "POST token", $"GET {ApiFixtures.PAYMENT_ID}", $"GET {ApiFixtures.PAYMENT_ID}");
        Http.Requests[1].Authorization.Should().Be(Bearer);
        Http.Requests[3].Authorization.Should().Be($"Bearer {newToken}");
        Http.Requests[4].Authorization.Should().Be($"Bearer {newToken}", "the renewed token is the one held from now on");
    }

    [Test]
    public async Task Second401IsNotTriedAgain()
    {
        RespondToken();
        Respond(HttpStatusCode.Unauthorized, "error-401-token");
        RespondToken();
        Respond(HttpStatusCode.Unauthorized, "error-401-token");

        var action = () => Client.CreatePaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PaymentRequest());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(401);
        exception.CredentialsRejected.Should().BeTrue();
        Http.Requests.Should().HaveCount(4);
    }

    [Test]
    public async Task CredentialsRefusedAtTheRenewalEndTheCall()
    {
        RespondToken();
        Respond(HttpStatusCode.Unauthorized, "error-401-token");
        Respond(HttpStatusCode.Unauthorized, "error-401");
        var credentials = ApiFixtures.Credentials();

        var action = () => Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.CredentialsRejected.Should().BeTrue();
        exception.Message.Should().Contain("POST /oauth2/token");
        Http.Requests.Should().HaveCount(3);
        TokenCache.Get(credentials).Should().BeNull();
    }

    [Test]
    public async Task ExpiredTokenIsRenewedBeforeTheCall()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "payment-paid");
        RespondToken();
        Respond(HttpStatusCode.OK, "payment-paid");
        var credentials = ApiFixtures.Credentials();

        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);
        Client.Now = Start.AddMinutes(14).AddSeconds(30);
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        Http.Requests.Should().HaveCount(4);
    }

    [Test]
    public async Task NoAnswerToTheTokenRequestEndsTheCall()
    {
        Http.Respond(_ => throw new HttpRequestException("Connection refused"));

        var action = () => Client.GetPaymentAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID);

        (await action.Should().ThrowAsync<GoPayApiException>()).Which.NoAnswer.Should().BeTrue();
        Http.Requests.Should().HaveCount(1);
    }

    #endregion

    #region Exchange log

    [Test]
    public async Task EveryCallIsReportedToTheRecorder()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        Respond(HttpStatusCode.OK, "payment-paid");

        await Client.CreatePaymentAsync(ApiFixtures.Credentials(isProduction: true), ApiFixtures.PaymentRequest(), 42);
        await Client.GetPaymentAsync(ApiFixtures.Credentials(isProduction: true), ApiFixtures.PAYMENT_ID);

        Recorder.Records.Select(record => $"{record.Method} {record.Path} {record.StatusCode}").Should().Equal(
            "POST /oauth2/token 200",
            $"POST /eshops/{ApiFixtures.GO_ID}/payments 201",
            $"GET /payments/{ApiFixtures.PAYMENT_ID} 200");
        Recorder.Records.Should().OnlyContain(record => record.Direction == GoPayExchangeDirection.Request && record.IsProduction &&
            record.GoId == ApiFixtures.GO_ID && record.CreatedOnUtc == Start && record.DurationMilliseconds >= 0 && record.Error == null);

        Recorder.Records[0].OrderId.Should().BeNull();
        Recorder.Records[0].GoPayPaymentId.Should().BeNull();
        Recorder.Records[1].OrderId.Should().Be(42);
        Recorder.Records[1].GoPayPaymentId.Should().Be(ApiFixtures.PAYMENT_ID, "the identifier of a new payment is taken from GoPay's answer");
        Recorder.Records[2].OrderId.Should().BeNull();
        Recorder.Records[2].GoPayPaymentId.Should().Be(ApiFixtures.PAYMENT_ID);
    }

    [Test]
    public async Task ContentIsHandedOverOnlyWhileTheDebugLogIsOn()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        Respond(HttpStatusCode.OK, "payment-paid");

        await Client.CreatePaymentAsync(ApiFixtures.Credentials(recordContent: false), ApiFixtures.PaymentRequest());
        await Client.GetPaymentAsync(ApiFixtures.Credentials(recordContent: true), ApiFixtures.PAYMENT_ID);

        Recorder.Records.Take(2).Should().OnlyContain(record => !record.RecordContent && record.RequestContent == null && record.ResponseContent == null);
        var recorded = Recorder.Records[2];
        recorded.RecordContent.Should().BeTrue();
        recorded.RequestContent.Should().StartWith($"GET {ApiFixtures.TEST_URL}/payments/{ApiFixtures.PAYMENT_ID}\n")
            .And.Contain("Authorization: Bearer [removed]")
            .And.Contain($"User-Agent: {GoPayDefaults.UserAgent}");
        recorded.ResponseContent.Should().StartWith("HTTP 200 OK\n").And.Contain("\"state\":\"PAID\"");
    }

    [Test]
    public async Task FailingRecorderDoesNotStopACall()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "payment-created");
        Recorder.Fails = true;

        var payment = await Client.CreatePaymentAsync(ApiFixtures.Credentials(recordContent: true), ApiFixtures.PaymentRequest());

        payment.Id.Should().Be(ApiFixtures.PAYMENT_ID);
    }

    #endregion

    /// <summary>
    /// Shows the time limit the client works with when nothing overrides it
    /// </summary>
    private class ExposedClient : GoPayHttpClient
    {
        public ExposedClient() : base(new GoPayTokenCache(), new HttpClient(), new RecordingExchangeRecorder())
        {
        }

        public TimeSpan Limit => RequestTimeout;
    }
}
