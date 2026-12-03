using Nop.Core.Domain.Orders;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// The status check with a short wait for another request that is marking the same order as paid.
/// In the tests "the other request" is played inside the first one, so it can never see the first one finish:
/// the real wait of seconds would only make the tests slow
/// </summary>
public class FastSynchronizer : GoPaySynchronizer
{
    public FastSynchronizer(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayClaimService claimService,
        GoPayCurrencyService currencyService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayNoteService noteService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
        GoPayRefundService refundService,
        GoPaySettingsProvider settingsProvider,
        ILogger logger,
        IOrderProcessingService orderProcessingService,
        IRepository<Order> orderRepository)
        : base(accountStateService, alertService, claimService, currencyService, goPayHttpClient, localeService, noteService,
            paymentRecordService, refundRecordService, refundService, settingsProvider, logger, orderProcessingService, orderRepository)
    {
    }

    /// <summary>
    /// Gets or sets the longest time a request waits for another one; the same for every instance, reset before each test
    /// </summary>
    public static TimeSpan WaitTime { get; set; } = DefaultWaitTime;

    public static TimeSpan DefaultWaitTime => TimeSpan.FromMilliseconds(60);

    protected override TimeSpan ClaimWaitTime => WaitTime;

    protected override TimeSpan ClaimWaitStep => TimeSpan.FromMilliseconds(5);
}
