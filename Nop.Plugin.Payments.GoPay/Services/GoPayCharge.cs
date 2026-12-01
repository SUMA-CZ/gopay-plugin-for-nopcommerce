namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents what is charged through GoPay for an order total: the currency, the amount and the rate used
/// </summary>
public class GoPayCharge
{
    /// <summary>
    /// Gets or sets the code of the charged currency
    /// </summary>
    public string CurrencyCode { get; set; }

    /// <summary>
    /// Gets or sets the charged amount in the charged currency
    /// </summary>
    public decimal Amount { get; set; }

    /// <summary>
    /// Gets or sets the charged amount in minor units of the charged currency, as it is sent to GoPay
    /// </summary>
    public long AmountInMinorUnits { get; set; }

    /// <summary>
    /// Gets or sets the rate: units of the charged currency per unit of the order total
    /// </summary>
    public decimal Rate { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the fallback currency is charged, because the customer's currency is not accepted
    /// </summary>
    public bool IsFallbackCurrency { get; set; }
}
