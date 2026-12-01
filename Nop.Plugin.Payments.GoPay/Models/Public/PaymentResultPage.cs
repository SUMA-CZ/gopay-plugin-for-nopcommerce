namespace Nop.Plugin.Payments.GoPay.Models.Public;

/// <summary>
/// Represents the pages shown to the customer after a payment. The name of a page is part of the names of its texts
/// ("Plugins.Payments.GoPay.Pages.{page}.Title" and ".Text")
/// </summary>
public enum PaymentResultPage
{
    /// <summary>
    /// "We are waiting for your payment": the customer chose a way to pay and its result is not known yet
    /// </summary>
    Waiting,

    /// <summary>
    /// "Payment was not completed": the customer left the gateway without trying to pay
    /// </summary>
    NotCompleted,

    /// <summary>
    /// "Payment cancelled": the payment was cancelled and no attempt to pay failed
    /// </summary>
    Cancelled,

    /// <summary>
    /// "Payment failed": an attempt to pay failed, or the payment could not be created
    /// </summary>
    Failed,

    /// <summary>
    /// "Payment failed: the time to pay ran out"
    /// </summary>
    TimedOut,

    /// <summary>
    /// "We are verifying your payment": the result could not be found out, or it is one the plugin does not expect
    /// </summary>
    Verifying,

    /// <summary>
    /// "The order was cancelled": the order was cancelled in the meantime and cannot be paid
    /// </summary>
    OrderCancelled,

    /// <summary>
    /// "The order was cancelled" and the payment arrived nevertheless: the shop will get in touch
    /// </summary>
    OrderCancelledPaid,

    /// <summary>
    /// "Thank you, we will confirm your order by e-mail": the page for a visitor who is not known to be the order's customer.
    /// It says nothing about the order
    /// </summary>
    ThankYou
}
