using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the status check: the only code that changes an order because of GoPay.
/// The return, the notification, the event log, the webhook, the opened order and the admin button all lead here
/// </summary>
public class GoPaySynchronizer
{
    #region Fields

    private readonly GoPayHttpClient _goPayHttpClient;

    #endregion

    #region Ctor

    public GoPaySynchronizer(GoPayHttpClient goPayHttpClient)
    {
        _goPayHttpClient = goPayHttpClient;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Ask GoPay for the current state of a payment and bring its order in step with it.
    /// 1. The record of the payment is found; without one nothing happens.
    /// 2. GoPay is asked with the credentials of the environment and the GoID stored on the record.
    /// 3. The order number, the amount and the currency are compared with the record; on a mismatch nothing changes and the merchant is alerted.
    /// 4. The new state is stored and each effect on the order is applied at most once (see <see cref="GoPayClaimService"/>).
    /// An order whose payment method is not this plugin is never touched. An order is never cancelled.
    /// This method does not throw
    /// </summary>
    /// <param name="goPayPaymentId">GoPay payment identifier</param>
    /// <param name="source">Where the signal came from, one of <see cref="GoPayDefaults.SignalSource"/></param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result of the status check
    /// </returns>
    public virtual Task<GoPaySyncResult> SynchronizeAsync(string goPayPaymentId, string source)
    {
        throw new NotImplementedException();
    }

    #endregion
}
