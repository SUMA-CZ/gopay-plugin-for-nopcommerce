using Nop.Services.Logging;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that alerts the merchant when a human must act
/// </summary>
public class GoPayAlertService
{
    #region Fields

    private readonly ILogger _logger;

    #endregion

    #region Ctor

    public GoPayAlertService(ILogger logger)
    {
        _logger = logger;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Raise an alert: one entry in the system log
    /// "GoPay alert [code]: sentence Store: ... Order: ... GoPay payment: ... GoPay: ..."
    /// at the level the code has (see <see cref="GoPayDefaults.AlertCode"/>).
    /// A channel that fails affects neither the caller nor the other channels: this method never throws
    /// </summary>
    /// <param name="alertCode">Alert code, one of <see cref="GoPayDefaults.AlertCode"/></param>
    /// <param name="context">What the alert is about</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task RaiseAsync(string alertCode, GoPayAlertContext context)
    {
        throw new NotImplementedException();
    }

    #endregion
}
