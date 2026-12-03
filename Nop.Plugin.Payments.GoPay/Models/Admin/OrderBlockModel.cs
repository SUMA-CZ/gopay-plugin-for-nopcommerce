using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.GoPay.Models.Admin;

/// <summary>
/// Represents the GoPay block of the admin order page: every GoPay payment made for the order, with its refunds
/// </summary>
public record OrderBlockModel : BaseNopModel
{
    #region Properties

    /// <summary>
    /// Gets or sets the order identifier
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the current admin has folded the block away
    /// </summary>
    public bool HideBlock { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the current admin may use the button "Check status with GoPay now":
    /// as every admin function of the plugin it takes the permission to manage payment methods
    /// </summary>
    public bool CanCheckStatus { get; set; }

    /// <summary>
    /// Gets or sets the payments of the order, newest first
    /// </summary>
    public IList<PaymentModel> Payments { get; set; } = new List<PaymentModel>();

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents a GoPay payment of the order
    /// </summary>
    public record PaymentModel : BaseNopModel
    {
        /// <summary>
        /// Gets or sets the GoPay payment identifier
        /// </summary>
        public string GoPayPaymentId { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the payment was created in the production environment
        /// </summary>
        public bool IsProduction { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the order was paid by this payment
        /// </summary>
        public bool PaidTheOrder { get; set; }

        /// <summary>
        /// Gets or sets the date and time the payment was created, in the time of the admin
        /// </summary>
        public DateTime CreatedOn { get; set; }

        /// <summary>
        /// Gets or sets the date and time GoPay was last asked about the payment, in the time of the admin
        /// </summary>
        public DateTime? LastCheckedOn { get; set; }

        /// <summary>
        /// Gets or sets the charged amount with its currency
        /// </summary>
        public string Amount { get; set; }

        /// <summary>
        /// Gets or sets the state, as the string GoPay sent
        /// </summary>
        public string State { get; set; }

        /// <summary>
        /// Gets or sets the payment instrument used, when GoPay reported it
        /// </summary>
        public string PaymentInstrument { get; set; }

        /// <summary>
        /// Gets or sets the reason of a failed attempt to pay, when GoPay reported it
        /// </summary>
        public string FailReason { get; set; }

        /// <summary>
        /// Gets or sets the last answer of GoPay about the payment, as readable JSON
        /// </summary>
        public string LastResponse { get; set; }

        /// <summary>
        /// Gets or sets the refunds of the payment, oldest first
        /// </summary>
        public IList<RefundModel> Refunds { get; set; } = new List<RefundModel>();
    }

    /// <summary>
    /// Represents a GoPay refund of a payment
    /// </summary>
    public record RefundModel : BaseNopModel
    {
        /// <summary>
        /// Gets or sets the GoPay refund identifier
        /// </summary>
        public string GoPayRefundId { get; set; }

        /// <summary>
        /// Gets or sets the date and time the refund was requested, in the time of the admin
        /// </summary>
        public DateTime CreatedOn { get; set; }

        /// <summary>
        /// Gets or sets the refunded amount with its currency
        /// </summary>
        public string Amount { get; set; }

        /// <summary>
        /// Gets or sets the state, as the string GoPay sent
        /// </summary>
        public string State { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the refund was issued in the GoPay account; otherwise requested from the shop
        /// </summary>
        public bool IssuedAtGoPay { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the refund is recorded on the order
        /// </summary>
        public bool Recorded { get; set; }
    }

    #endregion
}
