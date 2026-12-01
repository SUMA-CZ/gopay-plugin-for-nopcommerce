using Nop.Core.Domain.Orders;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Tests.Refunds;

/// <summary>
/// The refund service with a short wait for another request that is recording refunds on the same order
/// </summary>
public class FastRefundService : GoPayRefundService
{
    public FastRefundService(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayClaimService claimService,
        GoPayCurrencyService currencyService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayNoteService noteService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
        GoPaySettingsProvider settingsProvider,
        ILogger logger,
        IOrderProcessingService orderProcessingService,
        IRepository<Order> orderRepository)
        : base(accountStateService, alertService, claimService, currencyService, goPayHttpClient, localeService, noteService,
            paymentRecordService, refundRecordService, settingsProvider, logger, orderProcessingService, orderRepository)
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
