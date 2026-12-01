using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for what the plugin knows about each GoPay account (an environment together with a GoID)
/// </summary>
public class GoPayAccountStateService
{
    #region Fields

    private readonly IRepository<GoPayAccountState> _accountStateRepository;

    #endregion

    #region Ctor

    public GoPayAccountStateService(IRepository<GoPayAccountState> accountStateRepository)
    {
        _accountStateRepository = accountStateRepository;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get the state of an account
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the account state; null when nothing is known about the account
    /// </returns>
    public virtual Task<GoPayAccountState> GetAsync(bool isProduction, string goId)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Change the state of an account. The row is read fresh from the database (and created when it does not exist yet),
    /// the change is applied to it and it is saved. Use it for every write, with a change that touches only
    /// the values the caller owns, so that writers of other values are not overwritten with stale data
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <param name="change">Change to apply</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the account state after the change
    /// </returns>
    public virtual Task<GoPayAccountState> UpdateAsync(bool isProduction, string goId, Action<GoPayAccountState> change)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get a value indicating whether GoPay accepted the credentials of an account when they were last checked.
    /// No call to GoPay is made
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the credentials were accepted; false when they were rejected or never checked
    /// </returns>
    public virtual Task<bool> AreCredentialsAcceptedAsync(bool isProduction, string goId)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Record that GoPay accepted the credentials of an account
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <param name="grantedScopes">Scopes GoPay granted (space-separated)</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task SetCredentialsAcceptedAsync(bool isProduction, string goId, string grantedScopes)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Record that GoPay rejected the credentials of an account; the payment option then leaves the checkout
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <param name="error">GoPay's own answer</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task SetCredentialsRejectedAsync(bool isProduction, string goId, string error)
    {
        throw new NotImplementedException();
    }

    #endregion
}
