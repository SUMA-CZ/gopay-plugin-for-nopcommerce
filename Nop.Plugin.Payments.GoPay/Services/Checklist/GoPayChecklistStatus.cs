namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents how an item of the checklist stands
/// </summary>
public enum GoPayChecklistStatus
{
    /// <summary>
    /// Nothing to do
    /// </summary>
    Ok = 0,

    /// <summary>
    /// Payments work, but the merchant should know
    /// </summary>
    Warning = 1,

    /// <summary>
    /// Payments do not work, or not for everyone, until this is fixed
    /// </summary>
    Problem = 2
}
