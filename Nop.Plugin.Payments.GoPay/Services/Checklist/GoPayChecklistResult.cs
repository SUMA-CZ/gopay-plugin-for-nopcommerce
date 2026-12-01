namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents one finding of the checklist: how it stands, one sentence that says what is wrong and what to do,
/// and where it is fixed
/// </summary>
public class GoPayChecklistResult
{
    #region Ctor

    public GoPayChecklistResult(GoPayChecklistStatus status, string message, string url = null)
    {
        Status = status;
        Message = message;
        Url = url;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets how the item stands
    /// </summary>
    public GoPayChecklistStatus Status { get; }

    /// <summary>
    /// Gets the sentence for the merchant
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// Gets the address of the admin page where it is fixed, relative to the application ("~/Admin/..."); null when there is none
    /// </summary>
    public string Url { get; }

    #endregion
}
