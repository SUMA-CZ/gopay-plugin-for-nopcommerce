using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Logging;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Tests.Payments;

/// <summary>
/// The alert service without the thresholds of "payments cannot be created" and "event log unreadable":
/// the first occurrence alerts the merchant. The repeat interval stays
/// </summary>
public class ImmediateAlertService : GoPayAlertService
{
    public ImmediateAlertService(GoPayAlertMessageService alertMessageService,
        GoPayAlertRecordService alertRecordService,
        GoPayLocaleService localeService,
        GoPaySettingsProvider settingsProvider,
        ILogger logger,
        IStoreService storeService)
        : base(alertMessageService, alertRecordService, localeService, settingsProvider, logger, storeService)
    {
    }

    protected override int CreateFailureCount => 1;

    protected override TimeSpan EventLogUnreadableAfter => TimeSpan.Zero;
}
