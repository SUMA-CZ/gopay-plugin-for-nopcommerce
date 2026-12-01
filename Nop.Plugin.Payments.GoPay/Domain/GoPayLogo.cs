namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents the logo shown next to the payment option in checkout
/// </summary>
public enum GoPayLogo
{
    /// <summary>
    /// A neutral "card payment" logo shipped with the plugin
    /// </summary>
    Neutral = 0,

    /// <summary>
    /// The logo of GoPay
    /// </summary>
    GoPay = 1,

    /// <summary>
    /// No logo
    /// </summary>
    None = 2
}
