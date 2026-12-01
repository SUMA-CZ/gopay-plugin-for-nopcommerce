using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;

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

    #region Utilities

    /// <summary>
    /// Get the state of an account by its key
    /// </summary>
    /// <param name="accountKey">Account key</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the account state; null when there is none
    /// </returns>
    protected virtual async Task<GoPayAccountState> GetByAccountKeyAsync(string accountKey)
    {
        //always read from the database: the row is written by several requests and by the schedule task
        return await _accountStateRepository.Table.FirstOrDefaultAsync(accountState => accountState.AccountKey == accountKey);
    }

    /// <summary>
    /// Get the state of an account; the row is created when it does not exist yet.
    /// Two requests may create it at the same moment: the unique index on the account key lets one insert through
    /// and the other request uses the row of the first
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the account state
    /// </returns>
    protected virtual async Task<GoPayAccountState> GetOrCreateAsync(bool isProduction, string goId)
    {
        var accountKey = GoPayCredentials.GetAccountKey(isProduction, goId);
        var accountState = await GetByAccountKeyAsync(accountKey);
        if (accountState is not null)
            return accountState;

        accountState = new GoPayAccountState
        {
            AccountKey = accountKey,
            IsProduction = isProduction,
            GoId = goId.Trim()
        };

        try
        {
            await _accountStateRepository.InsertAsync(accountState, false);

            return accountState;
        }
        catch
        {
            //each database driver reports a duplicate key with its own exception, so the row is looked for instead:
            //it exists - another request created it meanwhile; it does not exist - the insert failed for another reason
            var existingAccountState = await GetByAccountKeyAsync(accountKey);
            if (existingAccountState is null)
                throw;

            return existingAccountState;
        }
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
    public virtual async Task<GoPayAccountState> GetAsync(bool isProduction, string goId)
    {
        if (string.IsNullOrWhiteSpace(goId))
            return null;

        return await GetByAccountKeyAsync(GoPayCredentials.GetAccountKey(isProduction, goId));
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
    public virtual async Task<GoPayAccountState> UpdateAsync(bool isProduction, string goId, Action<GoPayAccountState> change)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(goId);
        ArgumentNullException.ThrowIfNull(change);

        var accountState = await GetOrCreateAsync(isProduction, goId);
        var (accountKey, storedGoId) = (accountState.AccountKey, accountState.GoId);

        change(accountState);

        //what identifies the row is not for the caller to change
        accountState.AccountKey = accountKey;
        accountState.IsProduction = isProduction;
        accountState.GoId = storedGoId;

        //nopCommerce saves the whole row: between the read above and this write another writer's change can be lost.
        //The time in between is kept as short as possible; nothing that takes time belongs into the change
        await _accountStateRepository.UpdateAsync(accountState, false);

        return accountState;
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
    public virtual async Task<bool> AreCredentialsAcceptedAsync(bool isProduction, string goId)
    {
        return (await GetAsync(isProduction, goId))?.CredentialsAccepted ?? false;
    }

    /// <summary>
    /// Record that GoPay accepted the credentials of an account
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <param name="grantedScopes">Scopes GoPay granted (space-separated)</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task SetCredentialsAcceptedAsync(bool isProduction, string goId, string grantedScopes)
    {
        await UpdateAsync(isProduction, goId, accountState =>
        {
            accountState.CredentialsAccepted = true;
            accountState.CredentialsCheckedOnUtc = DateTime.UtcNow;
            accountState.CredentialsError = null;
            accountState.GrantedScopes = grantedScopes;
        });
    }

    /// <summary>
    /// Record that it is not known whether GoPay accepts the credentials: they were changed and GoPay did not answer.
    /// The payment option is not offered with them, and nothing treats them as rejected; the next successful call tells
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <param name="error">Why GoPay could not be asked</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task SetCredentialsNotCheckedAsync(bool isProduction, string goId, string error)
    {
        await UpdateAsync(isProduction, goId, accountState =>
        {
            accountState.CredentialsAccepted = false;
            accountState.CredentialsCheckedOnUtc = null;
            accountState.CredentialsError = error;
        });
    }

    /// <summary>
    /// Get a value indicating whether the credentials of an account were not accepted when they were last checked.
    /// No call to GoPay is made. Credentials that were never checked are neither accepted nor rejected
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the last check of the credentials did not end with them accepted
    /// </returns>
    public virtual async Task<bool> AreCredentialsRejectedAsync(bool isProduction, string goId)
    {
        return await GetAsync(isProduction, goId) is { CredentialsAccepted: false, CredentialsCheckedOnUtc: not null };
    }

    /// <summary>
    /// Record that GoPay rejected the credentials of an account; the payment option then leaves the checkout.
    /// The scopes granted earlier are left as they are
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <param name="error">GoPay's own answer</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when this is news: the credentials were accepted or never checked before.
    /// Whoever gets true alerts the merchant; a rejection that is known already is not alerted again
    /// </returns>
    public virtual async Task<bool> SetCredentialsRejectedAsync(bool isProduction, string goId, string error)
    {
        var news = false;
        await UpdateAsync(isProduction, goId, accountState =>
        {
            news = accountState.CredentialsAccepted || accountState.CredentialsCheckedOnUtc is null;
            accountState.CredentialsAccepted = false;
            accountState.CredentialsCheckedOnUtc = DateTime.UtcNow;
            accountState.CredentialsError = error;
        });

        return news;
    }

    #endregion
}
