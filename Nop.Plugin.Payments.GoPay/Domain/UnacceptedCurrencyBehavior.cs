namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents what happens when the customer shops in a currency that is not accepted
/// </summary>
public enum UnacceptedCurrencyBehavior
{
    /// <summary>
    /// The payment option is not offered
    /// </summary>
    DoNotOffer = 0,

    /// <summary>
    /// The customer is charged in the fallback currency, converted with the exchange rate of the shop
    /// </summary>
    ChargeFallbackCurrency = 1
}
