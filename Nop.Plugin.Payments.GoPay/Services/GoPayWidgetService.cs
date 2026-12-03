using Nop.Core.Domain.Cms;
using Nop.Services.Configuration;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that keeps the plugin among the active widgets. As a widget it shows the charged amount on the confirm
/// step of checkout and the GoPay block on the admin order page. The plugin is not in nopCommerce's list of widgets, so nobody
/// switches it on or off there; what the merchant activates is the payment option
/// </summary>
public class GoPayWidgetService
{
    #region Fields

    private readonly ISettingService _settingService;

    #endregion

    #region Ctor

    public GoPayWidgetService(ISettingService settingService)
    {
        _settingService = settingService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Put the plugin among the active widgets unless it is there
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task ActivateAsync()
    {
        //the values shared by all stores, the ones nopCommerce's own pages change
        var widgetSettings = await _settingService.LoadSettingAsync<WidgetSettings>();
        if (widgetSettings.ActiveWidgetSystemNames.Contains(GoPayDefaults.SystemName, StringComparer.OrdinalIgnoreCase))
            return;

        widgetSettings.ActiveWidgetSystemNames.Add(GoPayDefaults.SystemName);
        await _settingService.SaveSettingAsync(widgetSettings);
    }

    #endregion
}
