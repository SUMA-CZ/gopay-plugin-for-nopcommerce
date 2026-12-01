using Nop.Core;

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents a GoPay refund of a payment created by the plugin, requested from nopCommerce or issued in the GoPay account
/// </summary>
public class GoPayRefund : BaseEntity
{
    /// <summary>
    /// Gets or sets the refund identifier given by GoPay (unique)
    /// </summary>
    public string GoPayRefundId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the record of the refunded payment
    /// </summary>
    public int PaymentRecordId { get; set; }

    /// <summary>
    /// Gets or sets the payment identifier given by GoPay
    /// </summary>
    public string GoPayPaymentId { get; set; }

    /// <summary>
    /// Gets or sets the order identifier
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the refunded amount in minor units of the currency of the payment
    /// </summary>
    public long AmountInMinorUnits { get; set; }

    /// <summary>
    /// Gets or sets the code of the currency of the payment
    /// </summary>
    public string CurrencyCode { get; set; }

    /// <summary>
    /// Gets or sets the amount in the currency of the order total (the primary store currency): what the merchant asked for,
    /// or, for a refund issued in the GoPay account, what was recorded on the order; null until it is known
    /// </summary>
    public decimal? OrderAmount { get; set; }

    /// <summary>
    /// Gets or sets the refund state, as the string GoPay sent
    /// </summary>
    public string State { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the origin of the refund
    /// </summary>
    public int OriginId { get; set; }

    /// <summary>
    /// Gets or sets where the refund was issued
    /// </summary>
    public GoPayRefundOrigin Origin
    {
        get => (GoPayRefundOrigin)OriginId;
        set => OriginId = (int)value;
    }

    /// <summary>
    /// Gets or sets the refunded amount of the order right before this refund was added to it; null until that is started.
    /// A request that takes over after another one died tells from it whether the order already carries the refund
    /// </summary>
    public decimal? OrderRefundedAmountBefore { get; set; }

    /// <summary>
    /// Gets or sets the date and time the refund was requested
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the stored state last changed
    /// </summary>
    public DateTime? UpdatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the settled refund was dealt with on the order: recorded as refunded,
    /// or found not to belong on it; null until then
    /// </summary>
    public DateTime? BookedOnUtc { get; set; }
}
