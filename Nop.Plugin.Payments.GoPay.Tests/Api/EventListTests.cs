using System.Net;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services.Api;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// Reading the event log: the filters, the pages followed to the end, all or nothing
/// </summary>
[TestFixture]
public class EventListTests : GoPayClientTest
{
    private static readonly DateTime _occurredAfter = new(2026, 7, 8, 12, 0, 0, DateTimeKind.Utc);

    private static string FirstPageUrl =>
        $"{ApiFixtures.PRODUCTION_URL}/eshops/{ApiFixtures.GO_ID}/events?type=payments.*,refunds.*&occurred_after=2026-07-08T12%3A00%3A00.000Z&max_items=100";

    private static GoPayCredentials Credentials => ApiFixtures.Credentials(isProduction: true);

    [Test]
    public async Task FirstPageIsAskedWithTypesTimeAndTheLargestPage()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-2");

        await Client.GetEventsAsync(Credentials, _occurredAfter);

        var request = Http.Requests[1];
        request.Method.Should().Be("GET");
        request.Uri.AbsoluteUri.Should().Be(FirstPageUrl);
        request.Authorization.Should().Be($"Bearer {ApiFixtures.AccessToken}");
        Http.Requests.Should().HaveCount(2, "a page without next_page_url is the last one");
    }

    [Test]
    public async Task NextPageUrlIsFollowedToTheEnd()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-1");
        Respond(HttpStatusCode.OK, "events-page-2");

        var events = await Client.GetEventsAsync(Credentials, _occurredAfter);

        Http.Requests.Should().HaveCount(3);
        Http.Requests[2].Uri.AbsoluteUri.Should().Be($"{FirstPageUrl.Replace(",", "%2C")}&prev_item=01ARZ3NDEKTSV4RRFFQ69G5FAU",
            "the address GoPay gave is followed as it stands: GoPay writes the comma of the types as %2C");
        Http.Requests[2].Authorization.Should().Be($"Bearer {ApiFixtures.AccessToken}");

        events.Select(goPayEvent => goPayEvent.Id).Should().Equal(
            "01ARZ3NDEKTSV4RRFFQ69G5FAV", "01ARZ3NDEKTSV4RRFFQ69G5FAU", "01ARZ3NDEKTSV4RRFFQ69G5FAT", "01ARZ3NDEKTSV4RRFFQ69G5FAS");

        var paid = events[0];
        paid.Type.Should().Be("payments.paid");
        paid.OccurredAt.Should().Be(new DateTime(2026, 7, 8, 12, 4, 39, 123, DateTimeKind.Utc));
        paid.OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        paid.Data.PaymentId.Should().Be("300000001");
        paid.Data.ChargeId.Should().Be("9123456789");
        paid.Data.RefundId.Should().BeNull();

        var refunded = events[1];
        refunded.Type.Should().Be("refunds.succeeded");
        refunded.Data.PaymentId.Should().Be("300000002");
        refunded.Data.RefundId.Should().Be("700000001");
    }

    [Test]
    public async Task RecordedPagesOfTheSandboxAreFollowedToTheEnd()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-recorded-page-1");
        Respond(HttpStatusCode.OK, "events-recorded-page-2");
        Respond(HttpStatusCode.OK, "events-recorded-page-3");

        var events = await Client.GetEventsAsync(ApiFixtures.Credentials(), new DateTime(2026, 12, 1, 13, 10, 38, 182, DateTimeKind.Utc));

        const string query = "type=payments.*%2Crefunds.*&occurred_after=2026-12-01T13%3A10%3A38.182Z&max_items=11";
        Http.Requests.Skip(2).Select(request => request.Uri.AbsoluteUri).Should().Equal(
            $"{ApiFixtures.TEST_URL}/eshops/{ApiFixtures.GO_ID}/events?{query}&prev_item=01M8S2DJXE31J21FXE38JV4212",
            $"{ApiFixtures.TEST_URL}/eshops/{ApiFixtures.GO_ID}/events?{query}&prev_item=01M8S281JVMWH18BHQ810WZTSZ");
        events.Should().HaveCount(31);
        events.Select(goPayEvent => goPayEvent.Id).Should().OnlyHaveUniqueItems();
        events.Should().OnlyContain(goPayEvent => goPayEvent.Type == "payments.canceled" && !string.IsNullOrEmpty(goPayEvent.Data.PaymentId));
        events.Select(goPayEvent => goPayEvent.OccurredAt).Should().BeInDescendingOrder("GoPay returns the newest first");
        events[0].OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Test]
    public async Task UnknownEventTypeAndExtraFieldsPassThrough()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-2");

        var events = await Client.GetEventsAsync(Credentials, _occurredAfter);

        var unknown = events[0];
        unknown.Type.Should().Be("payments.disputed");
        unknown.Data.PaymentId.Should().Be("300000003");
        unknown.OccurredAt.Should().Be(new DateTime(2026, 7, 8, 12, 2, 0, 500, DateTimeKind.Utc));
    }

    [Test]
    public async Task TimeWithAnOffsetIsReadAsUtc()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.OK, "{\"items\":[{\"id\":\"01A\",\"type\":\"payments.paid\",\"occurred_at\":\"2026-07-08T14:04:39+02:00\",\"data\":{\"payment_id\":300000001}}]}");

        var events = await Client.GetEventsAsync(Credentials, _occurredAfter);

        events[0].OccurredAt.Should().Be(new DateTime(2026, 7, 8, 12, 4, 39, DateTimeKind.Utc));
        events[0].OccurredAt.Kind.Should().Be(DateTimeKind.Utc);
        events[0].Data.PaymentId.Should().Be("300000001");
    }

    [Test]
    public async Task NoEventsIsAnEmptyList()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.OK, "{\"items\":[]}");

        (await Client.GetEventsAsync(Credentials, _occurredAfter)).Should().BeEmpty();
    }

    [Test]
    public async Task FailedPageFailsTheWholeRead()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-1");
        Respond(HttpStatusCode.InternalServerError, "error-500");

        var action = () => Client.GetEventsAsync(Credentials, _occurredAfter);

        (await action.Should().ThrowAsync<GoPayApiException>()).Which.StatusCode.Should().Be(500);
    }

    [Test]
    public async Task PageThatCannotBeReadFailsTheWholeRead()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-1");
        Http.Respond(HttpStatusCode.OK, "{\"next_page_url\":null}");

        var action = () => Client.GetEventsAsync(Credentials, _occurredAfter);

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(200);
        exception.Message.Should().Contain("could not be read: it has no list of events");
    }

    [Test]
    public async Task TokenRefusedOnALaterPageIsRenewedOnce()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-1");
        Respond(HttpStatusCode.Unauthorized, "error-401-token");
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-2");

        var events = await Client.GetEventsAsync(Credentials, _occurredAfter);

        events.Should().HaveCount(4);
        Http.Requests.Should().HaveCount(5);
    }

    [TestCase("https://example.com/gp-gw/api/4.0/eshops/8123456789/events?prev_item=01A")]
    [TestCase("http://gate.gopay.com/gp-gw/api/4.0/eshops/8123456789/events?prev_item=01A")]
    [TestCase("https://gw.sandbox.gopay.com/gp-gw/api/4.0/eshops/8123456789/events?prev_item=01A")]
    public async Task AccessTokenIsNotSentToAnotherAddressThanGoPaysOfTheEnvironment(string nextPageUrl)
    {
        RespondToken();
        Http.Respond(HttpStatusCode.OK, $"{{\"items\":[],\"next_page_url\":\"{nextPageUrl}\"}}");

        var action = () => Client.GetEventsAsync(Credentials, _occurredAfter);

        (await action.Should().ThrowAsync<GoPayApiException>()).Which.Message.Should().Contain("the next page is not at GoPay's address");
        Http.Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task NextPageGivenAsAPathIsFollowedAtGoPay()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.OK, $"{{\"items\":[],\"next_page_url\":\"/gp-gw/api/4.0/eshops/{ApiFixtures.GO_ID}/events?max_items=100&prev_item=01A\"}}");
        Respond(HttpStatusCode.OK, "events-page-2");

        await Client.GetEventsAsync(Credentials, _occurredAfter);

        Http.Requests[2].Uri.AbsoluteUri.Should().Be($"{ApiFixtures.PRODUCTION_URL}/eshops/{ApiFixtures.GO_ID}/events?max_items=100&prev_item=01A");
    }

    [Test]
    public async Task PagesThatLeadBackAreNotWalkedForEver()
    {
        RespondToken();
        Http.Respond(HttpStatusCode.OK, $"{{\"items\":[],\"next_page_url\":\"{FirstPageUrl}\"}}");

        var action = () => Client.GetEventsAsync(Credentials, _occurredAfter);

        (await action.Should().ThrowAsync<GoPayApiException>()).Which.Message.Should().Contain("the pages of the event log do not end");
        Http.Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task OtherTypesCanBeAskedFor()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-2");
        Respond(HttpStatusCode.OK, "events-page-2");

        await Client.GetEventsAsync(Credentials, _occurredAfter, "payments.paid, refunds.*");
        await Client.GetEventsAsync(Credentials, _occurredAfter, "");

        Http.Requests[1].Uri.Query.Should().Be("?type=payments.paid,refunds.*&occurred_after=2026-07-08T12%3A00%3A00.000Z&max_items=100");
        Http.Requests[2].Uri.Query.Should().Be("?occurred_after=2026-07-08T12%3A00%3A00.000Z&max_items=100", "without a type GoPay returns every type");
    }

    [Test]
    public async Task LocalTimeIsSentAsUtcWithMilliseconds()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-2");
        var utc = new DateTime(2026, 7, 8, 12, 4, 39, 123, DateTimeKind.Utc).AddTicks(4567);

        await Client.GetEventsAsync(Credentials, utc.ToLocalTime());

        Http.Requests[1].Uri.Query.Should().Contain("occurred_after=2026-07-08T12%3A04%3A39.123Z");
    }

    [Test]
    public async Task UnknownTypeRefusedByGoPayIs400()
    {
        RespondToken();
        Respond(HttpStatusCode.BadRequest, "error-400-event-type");

        var action = () => Client.GetEventsAsync(Credentials, _occurredAfter, "plugin.invented");

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(400);
        exception.GoPayDetails.Should().Be("HTTP 400, BAD_REQUEST, Unknown event type: plugin.invented");
    }

    [Test]
    public async Task EveryPageIsReportedToTheRecorderWithItsQuery()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "events-page-1");
        Respond(HttpStatusCode.OK, "events-page-2");

        await Client.GetEventsAsync(Credentials, _occurredAfter);

        Recorder.Records.Select(record => record.Path).Should().Equal(
            "/oauth2/token",
            $"/eshops/{ApiFixtures.GO_ID}/events?type=payments.*,refunds.*&occurred_after=2026-07-08T12%3A00%3A00.000Z&max_items=100",
            $"/eshops/{ApiFixtures.GO_ID}/events?type=payments.*%2Crefunds.*&occurred_after=2026-07-08T12%3A00%3A00.000Z&max_items=100&prev_item=01ARZ3NDEKTSV4RRFFQ69G5FAU");
    }
}
