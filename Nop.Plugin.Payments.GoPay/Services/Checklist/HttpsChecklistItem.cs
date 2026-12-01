using Nop.Services.Helpers;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "the address of the shop is HTTPS"
/// </summary>
public class HttpsChecklistItem : GoPayChecklistItem
{
    #region Ctor

    public HttpsChecklistItem(IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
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
        foreach (var store in context.Stores)
        {
            if (Uri.TryCreate(store.Url, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps)
                continue;

            //GoPay refuses a return address that is not HTTPS in production; the test environment takes it
            results.Add(await ResultAsync(context.Settings.UseProduction ? GoPayChecklistStatus.Problem : GoPayChecklistStatus.Warning,
                GoPayDefaults.AdminPath.Stores, "Https.NotHttps", store.Name, store.Url));
        }

        if (!results.Any())
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "Https.Ok"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 40;

    #endregion
}
