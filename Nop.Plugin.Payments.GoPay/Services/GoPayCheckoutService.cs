using Nop.Core.Domain.Orders;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service behind the payment option in checkout: whether it is offered, its fee and its description.
/// It works with the current store and the current customer
/// </summary>
public class GoPayCheckoutService
{
    #region Fields

    private readonly ILocalizationService _localizationService;

    #endregion

    #region Ctor

    public GoPayCheckoutService(ILocalizationService localizationService)
    {
        _localizationService = localizationService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get a value indicating whether the payment option is hidden for a cart. It is offered only when the plugin can take
    /// the payment: it is configured, GoPay accepted the credentials of the active environment, there is a currency to charge
    /// and the cart has no recurring product. Only stored state is used, GoPay is never called
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true - hide; false - display
    /// </returns>
    public virtual Task<bool> HidePaymentMethodAsync(IList<ShoppingCartItem> cart)
    {
        //the option is not offered until package 1.5 implements the rule
        return Task.FromResult(true);
    }

    /// <summary>
    /// Get the additional fee of the payment option for a cart
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the additional handling fee
    /// </returns>
    public virtual Task<decimal> GetAdditionalHandlingFeeAsync(IList<ShoppingCartItem> cart)
    {
        //no fee until package 1.5 implements it
        return Task.FromResult(decimal.Zero);
    }

    /// <summary>
    /// Get the description of the payment option shown in checkout
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the description
    /// </returns>
    public virtual async Task<string> GetPaymentMethodDescriptionAsync()
    {
        return await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.PaymentMethodDescription");
    }

    #endregion
}
