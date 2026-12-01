using Nop.Core;

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents a GoPay payment created by the plugin for an order. An order can have several of them
/// </summary>
public class GoPayPayment : BaseEntity
{
    /// <summary>
    /// Gets or sets the order identifier
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the store the order was placed in
    /// </summary>
    public int StoreId { get; set; }

    /// <summary>
    /// Gets or sets the payment identifier given by GoPay (unique)
    /// </summary>
    public string GoPayPaymentId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the payment was created in the production environment; otherwise in the test environment
    /// </summary>
    public bool IsProduction { get; set; }

    /// <summary>
    /// Gets or sets the GoID the payment was created with
    /// </summary>
    public string GoId { get; set; }

    /// <summary>
    /// Gets or sets the charged amount in minor units of the currency (the "amount" GoPay works with)
    /// </summary>
    public long AmountInMinorUnits { get; set; }

    /// <summary>
    /// Gets or sets the code of the charged currency
    /// </summary>
    public string CurrencyCode { get; set; }

    /// <summary>
    /// Gets or sets the rate the payment was created with: units of the charged currency per unit of the order total
    /// </summary>
    public decimal Rate { get; set; }

    /// <summary>
    /// Gets or sets the order number sent to GoPay
    /// </summary>
    public string OrderNumber { get; set; }

    /// <summary>
    /// Gets or sets the payment state, as the string GoPay sent
    /// </summary>
    public string State { get; set; }

    /// <summary>
    /// Gets or sets the address of the payment on the gateway
    /// </summary>
    public string GatewayUrl { get; set; }

    /// <summary>
    /// Gets or sets the payment instrument used, when GoPay reports it
    /// </summary>
    public string PaymentInstrument { get; set; }

    /// <summary>
    /// Gets or sets the reason of a failed attempt to pay, when GoPay reports it
    /// </summary>
    public string FailReason { get; set; }

    /// <summary>
    /// Gets or sets the last answer of GoPay about the payment, as JSON without the payment secret
    /// </summary>
    public string LastResponse { get; set; }

    /// <summary>
    /// Gets or sets the date and time the payment was created
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time GoPay was last asked about the payment
    /// </summary>
    public DateTime? LastCheckedOnUtc { get; set; }
}
