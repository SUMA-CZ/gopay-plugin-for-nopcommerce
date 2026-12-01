using Nop.Services.Helpers;
using System.Globalization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the base of the items of the checklist: texts in the language of the admin, findings, times
/// </summary>
public abstract class GoPayChecklistItem : IGoPayChecklistItem
{
    #region Fields

    private readonly IDateTimeHelper _dateTimeHelper;
    private readonly Nop.Services.Localization.ILocalizationService _localizationService;

    #endregion

    #region Ctor

    protected GoPayChecklistItem(IDateTimeHelper dateTimeHelper,
        Nop.Services.Localization.ILocalizationService localizationService)
    {
        _dateTimeHelper = dateTimeHelper;
        _localizationService = localizationService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get a text of the checklist in the language of the admin
    /// </summary>
    /// <param name="name">Name of the text below "Plugins.Payments.GoPay.Checklist."</param>
    /// <param name="arguments">Values for the placeholders of the text</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    protected async Task<string> GetTextAsync(string name, params object[] arguments)
    {
        var text = await _localizationService.GetResourceAsync($"Plugins.Payments.GoPay.Checklist.{name}");

        return arguments is { Length: > 0 } ? string.Format(text, arguments) : text;
    }

    /// <summary>
    /// Create a finding
    /// </summary>
    /// <param name="status">How the item stands</param>
    /// <param name="url">Address of the admin page where it is fixed</param>
    /// <param name="name">Name of the text below "Plugins.Payments.GoPay.Checklist."</param>
    /// <param name="arguments">Values for the placeholders of the text</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the finding
    /// </returns>
    protected async Task<GoPayChecklistResult> ResultAsync(GoPayChecklistStatus status, string url, string name, params object[] arguments)
    {
        return new GoPayChecklistResult(status, await GetTextAsync(name, arguments), url);
    }

    /// <summary>
    /// Write a time in the time zone of the admin
    /// </summary>
    /// <param name="utc">Time</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    protected async Task<string> FormatTimeAsync(DateTime utc)
    {
        return (await _dateTimeHelper.ConvertToUserTimeAsync(utc, DateTimeKind.Utc)).ToString("g", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Get the name of the environment in use
    /// </summary>
    /// <param name="settings">Settings</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the name
    /// </returns>
    protected async Task<string> GetEnvironmentAsync(GoPaySettings settings)
    {
        return await _localizationService.GetResourceAsync(settings.UseProduction
            ? "Plugins.Payments.GoPay.Configuration.Connection.Production"
            : "Plugins.Payments.GoPay.Configuration.Connection.Test");
    }

    #endregion

    #region Methods

    /// <summary>
    /// Evaluate the item
    /// </summary>
    /// <param name="context">What the checklist is evaluated for</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the findings; at least one
    /// </returns>
    public abstract Task<IList<GoPayChecklistResult>> CheckAsync(GoPayChecklistContext context);

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public abstract int Order { get; }

    #endregion
}
