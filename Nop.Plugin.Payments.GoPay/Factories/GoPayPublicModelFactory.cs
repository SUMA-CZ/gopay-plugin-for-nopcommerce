using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Factories;

/// <summary>
/// Represents the factory of the models of the pages shown to the customer
/// </summary>
public class GoPayPublicModelFactory
{
    #region Fields

    private readonly GoPayPayAgainService _payAgainService;
    private readonly ILocalizationService _localizationService;

    /// <summary>
    /// The pages that offer to pay the order again
    /// </summary>
    private static readonly PaymentResultPage[] _pagesWithPayAgain =
    [
        PaymentResultPage.NotCompleted,
        PaymentResultPage.Cancelled,
        PaymentResultPage.Failed,
        PaymentResultPage.TimedOut
    ];

    #endregion

    #region Ctor

    public GoPayPublicModelFactory(GoPayPayAgainService payAgainService,
        ILocalizationService localizationService)
    {
        _payAgainService = payAgainService;
        _localizationService = localizationService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Prepare the model of a page shown to the customer after the payment.
    /// The texts are plain words in the customer's language; nothing GoPay sent is shown
    /// </summary>
    /// <param name="page">Page to show</param>
    /// <param name="order">Order; null (or the "thank you" page) for a page that says nothing about the order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the model
    /// </returns>
    public virtual async Task<PaymentResultModel> PreparePaymentResultModelAsync(PaymentResultPage page, Order order = null)
    {
        var model = new PaymentResultModel
        {
            Page = page,
            Title = await _localizationService.GetResourceAsync($"Plugins.Payments.GoPay.Pages.{page}.Title"),
            Text = await _localizationService.GetResourceAsync($"Plugins.Payments.GoPay.Pages.{page}.Text")
        };

        //the "thank you" page is for a visitor who may not be the order's customer
        if (order is null || page == PaymentResultPage.ThankYou)
            return model;

        model.ShowOrder = true;
        model.OrderId = order.Id;
        model.CustomOrderNumber = order.CustomOrderNumber;

        //always offered on these pages while the order can be paid; nopCommerce's setting for re-posting payments
        //governs only the "Retry payment" button of the order page
        if (_pagesWithPayAgain.Contains(page) && await _payAgainService.CanPayAsync(order))
        {
            model.CanPayAgain = true;
            model.PayAgainText = await _localizationService.GetResourceAsync(page == PaymentResultPage.NotCompleted
                ? "Plugins.Payments.GoPay.Pages.ContinuePaying"
                : "Plugins.Payments.GoPay.Pages.PayAgain");
        }

        return model;
    }

    #endregion
}
