using System.Text;
using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Plugin.Payments.GoPay.Tests.Sync;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Webhooks;

/// <summary>
/// A notification and a webhook about the same change, one after the other and taking turns: one effect on the order
/// </summary>
[TestFixture]
public class WebhookAndNotificationTests : SyncTest
{
    private WebhookSigner _signer;

    [SetUp]
    public void SetUpWebhook()
    {
        _signer = new WebhookSigner();
        Client.Setup(client => client.GetWebhookKeysAsync(It.IsAny<GoPayCredentials>())).ReturnsAsync(new List<SigningKey> { _signer.PublicKey });
        Client.Setup(client => client.GetRefundsAsync(It.IsAny<GoPayCredentials>(), It.IsAny<string>(), It.IsAny<int?>())).ReturnsAsync(new List<RefundDetails>());
    }

    [TearDown]
    public void TearDownWebhook()
    {
        _signer.Dispose();
    }

    private async Task<int> WebhookAsync(GoPayWebhookService service, string eventId = "01ARZ3NDEKTSV4RRFFQ69G5FAV")
    {
        var body = Encoding.UTF8.GetBytes($"{{\"id\":\"{eventId}\",\"type\":\"payments.paid\",\"occurred_at\":\"2026-12-01T12:04:39.123Z\",\"data\":{{\"payment_id\":\"{PAYMENT_ID}\"}}}}");

        return (await service.ReceiveAsync(body, _signer.Sign(body))).StatusCode;
    }

    private GoPayWebhookService NewWebhookRequest()
    {
        var context = NewContext();
        context.Use<GoPaySynchronizer>(context.Create<FastSynchronizer>());

        return context.Get<GoPayWebhookService>();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task NotificationAndWebhookOneAfterTheOtherMarkTheOrderOnce(bool notificationFirst)
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        if (notificationFirst)
            await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);
        (await WebhookAsync(NewWebhookRequest())).Should().Be(200);
        if (!notificationFirst)
            await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);

        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public void NotificationsAndWebhooksThatTakeTurnsMarkTheOrderOnce()
    {
        SingleThread.Run(async () =>
        {
            await ActivateOrderPaidEmailsAsync();
            var (order, payment) = await CreateOrderWithPaymentAsync();
            var details = Details(payment, GoPayDefaults.PaymentState.PAID);
            GoPayAnswers(PAYMENT_ID, async () =>
            {
                await Task.Yield();
                return details;
            });
            FastSynchronizer.WaitTime = TimeSpan.FromSeconds(30);

            var signals = new List<Task>();
            for (var i = 0; i < 4; i++)
            {
                var eventId = $"01ARZ3NDEKTSV4RRFFQ69G5F{i:D2}";
                signals.Add(WebhookAsync(NewWebhookRequest(), eventId));
                signals.Add(NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION));
            }

            await Task.WhenAll(signals);

            (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
            await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
        });
    }
}
