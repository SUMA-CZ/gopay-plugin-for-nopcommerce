namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents where a refund was issued
/// </summary>
public enum GoPayRefundOrigin
{
    /// <summary>
    /// Requested from the order page of nopCommerce
    /// </summary>
    Shop = 0,

    /// <summary>
    /// Issued outside the plugin, in the GoPay account
    /// </summary>
    GoPayAccount = 1
}
