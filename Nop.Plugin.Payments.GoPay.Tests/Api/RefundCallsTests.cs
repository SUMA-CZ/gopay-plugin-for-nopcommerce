using System.Net;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Payments.GoPay.Services.Api;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// Requesting a refund and reading the refunds of a payment against the answers the documentation gives
/// </summary>
[TestFixture]
public class RefundCallsTests : GoPayClientTest
{
    private static string Bearer => $"Bearer {ApiFixtures.AccessToken}";

    [Test]
    public async Task CreateSendsTheAmountAndReturnsTheRequestedRefund()
    {
        RespondToken();
        Respond(HttpStatusCode.Created, "refund-requested");

        var refund = await Client.CreateRefundAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID, 10000, 42);

        var request = Http.Requests[1];
        request.Method.Should().Be("POST");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/payments/{ApiFixtures.PAYMENT_ID}/refunds");
        request.Authorization.Should().Be(Bearer);
        request.ContentType.Should().Be("application/json");
        JToken.DeepEquals(JObject.Parse(request.Body), JObject.Parse("""{ "amount": 10000 }""")).Should().BeTrue(request.Body);

        refund.Id.Should().Be("3050123456");
        refund.State.Should().Be(GoPayDefaults.RefundState.REQUESTED);
        refund.Amount.Should().Be(10000);
        refund.Currency.Should().Be("CZK");
        refund.CreatedAt.Should().Be(new DateTime(2025, 12, 10, 10, 30, 0, DateTimeKind.Utc));
        refund.UpdatedAt.Should().BeNull();

        var record = Recorder.Records.Last();
        record.OrderId.Should().Be(42);
        record.GoPayPaymentId.Should().Be(ApiFixtures.PAYMENT_ID);
        record.StatusCode.Should().Be(201);
    }

    [Test]
    public async Task CreateRefusedByGoPayThrowsWithGoPaysOwnWords()
    {
        RespondToken();
        Respond(HttpStatusCode.Conflict, "error-409-refund");

        var exception = (await FluentActions.Awaiting(() => Client.CreateRefundAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID, 10000))
            .Should().ThrowAsync<GoPayApiException>()).Which;

        exception.StatusCode.Should().Be(409);
        exception.Error.Should().Be("CONFLICT");
        exception.GoPayDetails.Should().Be("HTTP 409, CONFLICT, Payment cannot be refunded in its current state");
    }

    [TestCase(0)]
    [TestCase(-100)]
    public async Task CreateDoesNotAskGoPayWithoutAnAmount(long amount)
    {
        await FluentActions.Awaiting(() => Client.CreateRefundAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID, amount))
            .Should().ThrowAsync<GoPayApiException>();

        Http.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task CreateAnswerWithoutARefundIdentifierIsNotARefund()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.Created, """{ "state": "REQUESTED", "amount": 10000, "currency": "CZK" }""");

        var exception = (await FluentActions.Awaiting(() => Client.CreateRefundAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID, 10000))
            .Should().ThrowAsync<GoPayApiException>()).Which;

        exception.Message.Should().Contain("could not be read");
    }

    [Test]
    public async Task ListReturnsEveryRefundWithStatesAndFieldsThePluginDoesNotKnow()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "refunds");

        var refunds = await Client.GetRefundsAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID, 42);

        var request = Http.Requests[1];
        request.Method.Should().Be("GET");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/payments/{ApiFixtures.PAYMENT_ID}/refunds");
        request.Authorization.Should().Be(Bearer);

        refunds.Select(refund => (refund.Id, refund.State, refund.Amount)).Should().Equal(
            ("3050123456", "SUCCESS", 4000L),
            ("3050123457", "FAILED", 2500L),
            ("3050123458", "REQUESTED", 1000L),
            ("3050123459", "REVERSED", 500L));
        refunds[0].UpdatedAt.Should().Be(new DateTime(2025, 12, 10, 10, 35, 0, DateTimeKind.Utc));
        refunds[2].UpdatedAt.Should().BeNull();
    }

    [Test]
    public async Task ListOfAPaymentWithoutRefundsIsEmpty()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.OK, "[]");

        (await Client.GetRefundsAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID)).Should().BeEmpty();
    }

    [Test]
    public async Task ListThatIsNotAnArrayCannotBeRead()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "refund-requested");

        var exception = (await FluentActions.Awaiting(() => Client.GetRefundsAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID))
            .Should().ThrowAsync<GoPayApiException>()).Which;

        exception.Message.Should().Contain("could not be read");
    }

    [Test]
    public async Task ListOfAnUnknownPaymentThrowsNotFound()
    {
        RespondToken();
        Respond(HttpStatusCode.NotFound, "error-404");

        var exception = (await FluentActions.Awaiting(() => Client.GetRefundsAsync(ApiFixtures.Credentials(), ApiFixtures.PAYMENT_ID))
            .Should().ThrowAsync<GoPayApiException>()).Which;

        exception.StatusCode.Should().Be(404);
    }
}
