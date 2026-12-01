using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.GoPay.Models.Public;

/// <summary>
/// Represents the model of a page shown to the customer after the payment
/// </summary>
public record PaymentResultModel : BaseNopModel
{
    #region Properties

    public int OrderId { get; set; }

    public string CustomOrderNumber { get; set; }

    #endregion
}
