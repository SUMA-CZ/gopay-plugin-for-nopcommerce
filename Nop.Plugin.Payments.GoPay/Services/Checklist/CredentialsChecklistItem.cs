using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Helpers;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "the credentials of the environment in use are filled in, GoPay accepts them
/// and has granted the permissions the plugin needs"
/// </summary>
public class CredentialsChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayAlertService _alertService;
    private readonly GoPayHttpClient _goPayHttpClient;

    #endregion

    #region Ctor

    public CredentialsChecklistItem(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayHttpClient goPayHttpClient,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _accountStateService = accountStateService;
        _alertService = alertService;
        _goPayHttpClient = goPayHttpClient;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Evaluate the item
    /// </summary>
    /// <param name="context">What the checklist is evaluated for</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the findings
    /// </returns>
    public override async Task<IList<GoPayChecklistResult>> CheckAsync(GoPayChecklistContext context)
    {
        var results = new List<GoPayChecklistResult>();
        var environment = await GetEnvironmentAsync(context.Settings);
        var credentials = context.Credentials;
        if (credentials is null)
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.ConfigurationPart.Connection, "Credentials.Missing", environment));

            return results;
        }

        //GoPay is asked now, unless it was asked a moment ago (the page is shown right after its credentials were saved and checked)
        string noAnswer = null;
        var state = await _accountStateService.GetAsync(credentials.IsProduction, credentials.GoId);
        if (context.ContactGoPay && !(state?.CredentialsCheckedOnUtc > DateTime.UtcNow - GoPayDefaults.CredentialsCheckFreshness))
        {
            var check = await _goPayHttpClient.CheckCredentialsAsync(credentials);
            if (check?.Accepted ?? false)
                await _accountStateService.SetCredentialsAcceptedAsync(credentials.IsProduction, credentials.GoId, check.GrantedScopes);
            else if (check is { Refused: true })
            {
                //as everywhere else: whoever learns that the credentials are no longer accepted alerts the merchant, not only the admin at this page
                if (await _accountStateService.SetCredentialsRejectedAsync(credentials.IsProduction, credentials.GoId, check.Error.GoPayDetails))
                {
                    await _alertService.RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, new GoPayAlertContext
                    {
                        Key = credentials.AccountKey,
                        StoreId = context.StoreScope > 0 ? context.StoreScope : null,
                        GoPayDetails = check.Error.GoPayDetails
                    });
                }
            }
            else
                noAnswer = check?.Error?.GoPayDetails ?? string.Empty;

            state = await _accountStateService.GetAsync(credentials.IsProduction, credentials.GoId);
        }

        if (state?.CredentialsAccepted ?? false)
        {
            results.Add(noAnswer is null
                ? await ResultAsync(GoPayChecklistStatus.Ok, null, "Credentials.Accepted", environment, credentials.GoId)
                : await ResultAsync(GoPayChecklistStatus.Warning, null, "Credentials.NoAnswer", environment, noAnswer));
        }
        else if (state?.CredentialsCheckedOnUtc is not null)
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.ConfigurationPart.Connection, "Credentials.Rejected",
                environment, state.CredentialsError));

            return results;
        }
        else
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.ConfigurationPart.Connection, "Credentials.NotChecked",
                environment, noAnswer));

            return results;
        }

        //what GoPay granted; when it did not say, nothing is reported as missing
        var granted = (state.GrantedScopes ?? string.Empty).Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var missing = granted.Length == 0
            ? []
            : GoPayDefaults.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Except(granted, StringComparer.Ordinal).ToList();
        foreach (var scope in missing)
        {
            //without the keys of the webhooks everything else still works
            var status = scope == GoPayDefaults.Scope.SHARED_READ ? GoPayChecklistStatus.Warning : GoPayChecklistStatus.Problem;
            results.Add(await ResultAsync(status, null, $"Permissions.Missing.{scope}", scope));
        }

        if (!missing.Any())
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "Permissions.Granted"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 10;

    #endregion
}
