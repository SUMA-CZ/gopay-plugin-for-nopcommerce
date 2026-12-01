using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Helpers;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "notifications and webhooks of GoPay arrive"
/// </summary>
public class SignalsChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly IRepository<GoPayPayment> _paymentRepository;

    #endregion

    #region Ctor

    public SignalsChecklistItem(GoPayAccountStateService accountStateService,
        IRepository<GoPayPayment> paymentRepository,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _accountStateService = accountStateService;
        _paymentRepository = paymentRepository;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Evaluate the item
    /// </summary>
    /// <param name="context">What the checklist is evaluated for</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the findings
    /// </returns>
    public override async Task<IList<GoPayChecklistResult>> CheckAsync(GoPayChecklistContext context)
    {
        var results = new List<GoPayChecklistResult>();
        if (context.Credentials is null)
            return results;

        var (isProduction, goId) = (context.Credentials.IsProduction, context.Credentials.GoId);
        var state = await _accountStateService.GetAsync(isProduction, goId);

        if (state?.LastNotificationOnUtc is not null)
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "Signals.LastNotification", await FormatTimeAsync(state.LastNotificationOnUtc.Value)));
        else
        {
            //payments were paid and GoPay never got through: the shop is probably not reachable from the internet
            var paid = await _paymentRepository.Table.CountAsync(payment => payment.IsProduction == isProduction && payment.GoId == goId &&
                (payment.State == GoPayDefaults.PaymentState.PAID || payment.State == GoPayDefaults.PaymentState.PARTIALLY_REFUNDED ||
                payment.State == GoPayDefaults.PaymentState.REFUNDED));
            results.Add(paid > 0
                ? await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.Stores, "Signals.NoNotification", paid)
                : await ResultAsync(GoPayChecklistStatus.Ok, null, "Signals.NoNotificationYet"));
        }

        //webhooks are optional: without them nothing is wrong
        results.Add(state?.LastWebhookOnUtc is not null
            ? await ResultAsync(GoPayChecklistStatus.Ok, null, "Signals.LastWebhook", await FormatTimeAsync(state.LastWebhookOnUtc.Value))
            : await ResultAsync(GoPayChecklistStatus.Ok, null, "Signals.NoWebhook"));

        if (state?.LastRefusedWebhookOnUtc > DateTime.UtcNow.AddDays(-GoPayDefaults.ChecklistAlertDays))
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.Log, "Signals.RefusedWebhook",
                await FormatTimeAsync(state.LastRefusedWebhookOnUtc.Value), state.LastRefusedWebhookReason));
        }

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 60;

    #endregion
}
