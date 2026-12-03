using Nop.Core;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service behind the payment option in checkout: whether it is offered, its fee and its description.
/// It works with the current store and the current customer
/// </summary>
public class GoPayCheckoutService
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayCurrencyService _currencyService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly IGenericAttributeService _genericAttributeService;
    private readonly ILocalizationService _localizationService;
    private readonly ILogger _logger;
    private readonly IOrderTotalCalculationService _orderTotalCalculationService;
    private readonly IPriceFormatter _priceFormatter;
    private readonly IShoppingCartService _shoppingCartService;
    private readonly IStoreContext _storeContext;
    private readonly IWorkContext _workContext;

    #endregion

    #region Ctor

    public GoPayCheckoutService(GoPayAccountStateService accountStateService,
        GoPayCurrencyService currencyService,
        GoPaySettingsProvider settingsProvider,
        IGenericAttributeService genericAttributeService,
        ILocalizationService localizationService,
        ILogger logger,
        IOrderTotalCalculationService orderTotalCalculationService,
        IPriceFormatter priceFormatter,
        IShoppingCartService shoppingCartService,
        IStoreContext storeContext,
        IWorkContext workContext)
    {
        _accountStateService = accountStateService;
        _currencyService = currencyService;
        _settingsProvider = settingsProvider;
        _genericAttributeService = genericAttributeService;
        _localizationService = localizationService;
        _logger = logger;
        _orderTotalCalculationService = orderTotalCalculationService;
        _priceFormatter = priceFormatter;
        _shoppingCartService = shoppingCartService;
        _storeContext = storeContext;
        _workContext = workContext;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Write an error to the system log; a failure to write it is ignored
    /// </summary>
    /// <param name="message">Message</param>
    /// <param name="exception">Exception</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task LogErrorAsync(string message, Exception exception)
    {
        try
        {
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} {message} {exception.Message}", exception);
        }
        catch
        {
            //ignored
        }
    }

    /// <summary>
    /// Get the sentence that tells the current customer the currency and the amount charged for the current cart,
    /// when it is the fallback currency
    /// </summary>
    /// <param name="selected">
    /// Whether this payment option is the selected one. The total of the cart then includes its additional fee and the amount is
    /// what will be charged. Before that the total holds the fee of whichever method was selected last: the amount is told
    /// from the total without a fee when this option has none, and not at all when it has one
    /// </param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the sentence; null when the customer is charged in the currency they shop in, or not at all
    /// </returns>
    private async Task<string> PrepareFallbackCurrencyTextAsync(bool selected)
    {
        var store = await _storeContext.GetCurrentStoreAsync();
        var settings = await _settingsProvider.GetSettingsAsync(store.Id);
        var customerCurrency = await _workContext.GetWorkingCurrencyAsync();

        var chargeCurrencyCode = await _currencyService.GetChargeCurrencyCodeAsync(settings, customerCurrency?.CurrencyCode);
        if (chargeCurrencyCode is null || chargeCurrencyCode.Equals(customerCurrency?.CurrencyCode, StringComparison.OrdinalIgnoreCase))
            return null;

        //the amount is known once the total of the cart is
        var customer = await _workContext.GetCurrentCustomerAsync();
        var cart = await _shoppingCartService.GetShoppingCartAsync(customer, ShoppingCartType.ShoppingCart, store.Id);
        var amountKnown = cart.Any() && customerCurrency is not null && (selected || settings.AdditionalFee == decimal.Zero);
        var charge = amountKnown
            ? await _currencyService.GetCartChargeAsync(cart, customerCurrency, settings, selected)
            : null;
        if (charge is null)
            return string.Format(await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.Checkout.FallbackCurrency.AmountUnknown"), chargeCurrencyCode);

        var language = await _workContext.GetWorkingLanguageAsync();
        var amount = await _priceFormatter.FormatPriceAsync(charge.Amount, true, charge.CurrencyCode, false, language.Id);

        return string.Format(await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.Checkout.FallbackCurrency"), charge.CurrencyCode, amount);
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
    public virtual async Task<bool> HidePaymentMethodAsync(IList<ShoppingCartItem> cart)
    {
        try
        {
            //configured for the active environment of the current store
            var store = await _storeContext.GetCurrentStoreAsync();
            var settings = await _settingsProvider.GetSettingsAsync(store.Id);
            var credentials = _settingsProvider.GetActiveCredentials(settings);
            if (credentials is null)
                return true;

            //a currency to charge for the currency the customer shops in
            var customerCurrency = await _workContext.GetWorkingCurrencyAsync();
            if (await _currencyService.GetChargeCurrencyCodeAsync(settings, customerCurrency?.CurrencyCode) is null)
            {
                //why the option is missing for a customer is otherwise hard to find out; the checklist names the cause as well
                if (settings.DebugLog)
                {
                    await _logger.InformationAsync($"{GoPayDefaults.LogPrefix} The payment option is not offered to a customer shopping in " +
                        $"{customerCurrency?.CurrencyCode}: the currency is not accepted and no fallback currency can be charged. Store: {store.Id}.");
                }

                return true;
            }

            //no recurring product
            if (cart is not null && await _shoppingCartService.ShoppingCartIsRecurringAsync(cart))
                return true;

            //credentials accepted by GoPay when they were last checked
            return !await _accountStateService.AreCredentialsAcceptedAsync(credentials.IsProduction, credentials.GoId);
        }
        catch (Exception exception)
        {
            //nopCommerce asks every payment method while it prepares the cart page and the checkout;
            //an exception here would break them for all payment methods
            await LogErrorAsync("It could not be decided whether the payment option is offered, so it is not.", exception);

            return true;
        }
    }

    /// <summary>
    /// Get the sentence that tells the customer that the payment option cannot be used for the order
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the sentence
    /// </returns>
    public virtual async Task<string> GetNotAvailableTextAsync()
    {
        return await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.Checkout.NotAvailable");
    }

    /// <summary>
    /// Get the additional fee of the payment option for a cart
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the additional handling fee
    /// </returns>
    public virtual async Task<decimal> GetAdditionalHandlingFeeAsync(IList<ShoppingCartItem> cart)
    {
        var store = await _storeContext.GetCurrentStoreAsync();
        var settings = await _settingsProvider.GetSettingsAsync(store.Id);

        return await _orderTotalCalculationService.CalculatePaymentAdditionalFeeAsync(cart, settings.AdditionalFee, settings.AdditionalFeePercentage);
    }

    /// <summary>
    /// Get the description of the payment option shown in checkout. When the customer is charged in the fallback currency,
    /// the description also states the currency, and the amount unless the option has an additional fee (the confirm step
    /// states the amount with the fee)
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the description
    /// </returns>
    public virtual async Task<string> GetPaymentMethodDescriptionAsync()
    {
        var description = await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.PaymentMethodDescription");

        try
        {
            var fallbackCurrencyText = await PrepareFallbackCurrencyTextAsync(false);
            if (!string.IsNullOrEmpty(fallbackCurrencyText))
                description = $"{description} {fallbackCurrencyText}";
        }
        catch (Exception exception)
        {
            await LogErrorAsync("The charged currency and amount could not be added to the description of the payment option.", exception);
        }

        return description;
    }

    /// <summary>
    /// Get the notice for the confirm step of checkout: the currency and the amount the current customer will be charged,
    /// when this payment option is the selected one and the fallback currency is charged
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the notice; null when there is nothing to tell
    /// </returns>
    public virtual async Task<string> GetFallbackCurrencyNoticeAsync()
    {
        try
        {
            var customer = await _workContext.GetCurrentCustomerAsync();
            var store = await _storeContext.GetCurrentStoreAsync();
            var selectedPaymentMethod = await _genericAttributeService
                .GetAttributeAsync<string>(customer, NopCustomerDefaults.SelectedPaymentMethodAttribute, store.Id);
            if (!GoPayDefaults.SystemName.Equals(selectedPaymentMethod, StringComparison.InvariantCultureIgnoreCase))
                return null;

            return await PrepareFallbackCurrencyTextAsync(true);
        }
        catch (Exception exception)
        {
            //the notice is rendered inside the confirm step of every customer; an exception here would break the step
            await LogErrorAsync("The notice about the charged currency and amount could not be prepared.", exception);

            return null;
        }
    }

    /// <summary>
    /// Get the address of the logo shown next to the payment option in checkout, as the merchant chose it for the current store:
    /// the neutral logo or the GoPay logo, both shipped with the plugin, or none
    /// </summary>
    /// <param name="pluginLogoUrl">Address of the logo nopCommerce prepared: the plugin icon, the file logo.png of the plugin directory</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the address; null for no logo
    /// </returns>
    public virtual async Task<string> GetLogoUrlAsync(string pluginLogoUrl)
    {
        //the logos lie in the same plugin directory as the icon
        string getUrl(string path) => string.IsNullOrEmpty(pluginLogoUrl)
            ? null
            : $"{pluginLogoUrl[..(pluginLogoUrl.LastIndexOf('/') + 1)]}{path}";

        var neutralLogoUrl = getUrl(GoPayDefaults.NeutralLogoPath);

        try
        {
            var store = await _storeContext.GetCurrentStoreAsync();
            var settings = await _settingsProvider.GetSettingsAsync(store.Id);
            switch (settings.Logo)
            {
                case GoPayLogo.None:
                    return null;

                case GoPayLogo.GoPay:
                    return getUrl(GoPayDefaults.GoPayLogoPath);

                default:
                    return neutralLogoUrl;
            }
        }
        catch (Exception exception)
        {
            await LogErrorAsync("The logo of the payment option could not be chosen.", exception);

            return neutralLogoUrl;
        }
    }

    /// <summary>
    /// Get the payment method logos shown under the payment option in checkout, as the merchant chose them for the current store
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the codes of the logos (see <see cref="GoPayPaymentMethodLogo"/>); empty for none
    /// </returns>
    public virtual async Task<IList<string>> GetPaymentMethodLogosAsync()
    {
        try
        {
            var store = await _storeContext.GetCurrentStoreAsync();
            var settings = await _settingsProvider.GetSettingsAsync(store.Id);

            return GoPayPaymentMethodLogo.Normalize(settings.PaymentMethodLogos);
        }
        catch (Exception exception)
        {
            await LogErrorAsync("The payment method logos could not be chosen.", exception);

            return new List<string>();
        }
    }

    #endregion
}
