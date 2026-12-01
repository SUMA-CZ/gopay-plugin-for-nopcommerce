using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.GoPay.Models.Public;

/// <summary>
/// Represents the model of a page shown to the customer after the payment
/// </summary>
public record PaymentResultModel : BaseNopModel
{
    #region Properties

    /// <summary>
    /// Gets or sets the page that is shown
    /// </summary>
    public PaymentResultPage Page { get; set; }

    /// <summary>
    /// Gets or sets the heading of the page, in the customer's language
    /// </summary>
    public string Title { get; set; }

    /// <summary>
    /// Gets or sets the explanation below the heading, in the customer's language
    /// </summary>
    public string Text { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the page shows the order number and the link to the order.
    /// False on a page for a visitor who is not known to be the order's customer; the order properties are empty then
    /// </summary>
    public bool ShowOrder { get; set; }

    /// <summary>
    /// Gets or sets the order identifier
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the order number the customer knows
    /// </summary>
    public string CustomOrderNumber { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the page has the button that starts paying the order again
    /// </summary>
    public bool CanPayAgain { get; set; }

    /// <summary>
    /// Gets or sets the text of the button that starts paying the order again
    /// </summary>
    public string PayAgainText { get; set; }

    #endregion
}
