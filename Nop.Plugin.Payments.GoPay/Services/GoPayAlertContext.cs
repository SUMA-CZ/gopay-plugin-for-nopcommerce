using Nop.Core.Domain.Orders;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents what an alert is about
/// </summary>
public class GoPayAlertContext
{
    /// <summary>
    /// Gets or sets the plain sentence that says what happened and what the merchant should do
    /// </summary>
    public string Message { get; set; }

    /// <summary>
    /// Gets or sets what tells this cause from others of the same alert code: the account, the currency, the refund.
    /// When null, an alert about an order or a payment is told apart by the payment or the order; an alert whose cause is
    /// a state of the shop or of the account (see <see cref="GoPayDefaults.AlertCode.CauseCodes"/>) by the store alone
    /// </summary>
    public string Key { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the store; when null the store of the order is used
    /// </summary>
    public int? StoreId { get; set; }

    /// <summary>
    /// Gets or sets the order, when the alert is about one
    /// </summary>
    public Order Order { get; set; }

    /// <summary>
    /// Gets or sets the GoPay payment identifier, when the alert is about one
    /// </summary>
    public string GoPayPaymentId { get; set; }

    /// <summary>
    /// Gets or sets GoPay's own values that go after the plain sentence: the state, or the HTTP status, the error name,
    /// the message and the detail (see <see cref="Api.GoPayApiException.GoPayDetails"/>)
    /// </summary>
    public string GoPayDetails { get; set; }
}
