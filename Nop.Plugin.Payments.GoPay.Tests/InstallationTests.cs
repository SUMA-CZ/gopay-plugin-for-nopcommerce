using AwesomeAssertions;
using Nop.Core.Domain.Cms;
using Nop.Core.Domain.Configuration;
using Nop.Core.Domain.Localization;
using Nop.Core.Domain.Payments;
using Nop.Core.Events;
using Nop.Core.Infrastructure;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Payments;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests;

/// <summary>
/// What installing, updating and uninstalling the plugin leaves in the shop
/// </summary>
[TestFixture]
public class InstallationTests : GoPayTest
{
    private const string DESCRIPTION_NAME = "Plugins.Payments.GoPay.PaymentMethodDescription";

    private Language _english;
    private Language _czech;

    [SetUp]
    public async Task SetUpAsync()
    {
        var languageService = GetService<ILanguageService>();
        _english = (await languageService.GetAllLanguagesAsync(true)).First(language => language.UniqueSeoCode == "en");
        _czech = new Language { Name = "Čeština", LanguageCulture = "cs-CZ", UniqueSeoCode = "cs", Published = true, DisplayOrder = 2 };
        await languageService.InsertLanguageAsync(_czech);
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        await NewPlugin().UninstallAsync();
        await GetService<ILanguageService>().DeleteLanguageAsync(_czech);
    }

    /// <summary>
    /// A new instance for every step, as nopCommerce makes one per request
    /// </summary>
    private GoPayPaymentMethod NewPlugin()
    {
        return new GoPayTestContext(ServiceProvider).Create<GoPayPaymentMethod>();
    }

    private static async Task<IList<Setting>> GetPluginSettingsAsync()
    {
        var prefix = $"{nameof(GoPaySettings)}.".ToLowerInvariant();

        return await GetService<IRepository<Setting>>().Table.Where(setting => setting.Name.ToLower().StartsWith(prefix)).ToListAsync();
    }

    private static async Task<IList<LocaleStringResource>> GetPluginResourcesAsync(int? languageId = null)
    {
        var prefix = $"{GoPayDefaults.LocaleResourcePrefix}.".ToLowerInvariant();
        var enumPrefix = $"{GoPayDefaults.EnumLocaleResourcePrefix}.".ToLowerInvariant();
        var friendlyName = GoPayDefaults.FriendlyNameLocaleResource.ToLowerInvariant();

        return await GetService<IRepository<LocaleStringResource>>().Table
            .Where(resource => resource.ResourceName.ToLower().StartsWith(prefix) || resource.ResourceName.ToLower().StartsWith(enumPrefix) ||
                resource.ResourceName.ToLower() == friendlyName)
            .Where(resource => languageId == null || resource.LanguageId == languageId)
            .ToListAsync();
    }

    private static async Task SwitchWidgetOffAsync()
    {
        var widgetSettings = GetService<WidgetSettings>();
        widgetSettings.ActiveWidgetSystemNames.Remove(GoPayDefaults.SystemName);
        await GetService<ISettingService>().SaveSettingAsync(widgetSettings);
    }

    [Test]
    public async Task InstallAddsDefaultSettings()
    {
        await NewPlugin().InstallAsync();

        (await GetPluginSettingsAsync()).Should().NotBeEmpty();
        var settings = await Get<GoPaySettingsProvider>().GetSettingsAsync(0);
        settings.UseProduction.Should().BeFalse();
        settings.AcceptedCurrencyCodes.Should().BeEmpty();
        settings.UnacceptedCurrencyBehavior.Should().Be(UnacceptedCurrencyBehavior.DoNotOffer);
        settings.AdditionalFee.Should().Be(decimal.Zero);
        settings.DebugLog.Should().BeFalse();
        Get<GoPaySettingsProvider>().GetActiveCredentials(settings).Should().BeNull("nothing is configured after installation");
    }

    [Test]
    public async Task InstallAddsEnglishTextsToEveryLanguageAndCzechTextsToCzech()
    {
        await NewPlugin().InstallAsync();

        var english = GoPayLocaleService.LoadResources("en");
        var czech = GoPayLocaleService.LoadResources("cs");

        (await GetPluginResourcesAsync(_english.Id)).Select(resource => resource.ResourceName)
            .Should().BeEquivalentTo(english.Keys.Select(name => name.ToLowerInvariant()));
        (await GetPluginResourcesAsync(_czech.Id)).Select(resource => resource.ResourceName)
            .Should().BeEquivalentTo(english.Keys.Select(name => name.ToLowerInvariant()));

        var localizationService = GetService<ILocalizationService>();
        (await localizationService.GetResourceAsync(DESCRIPTION_NAME, _english.Id)).Should().Be(english[DESCRIPTION_NAME]);
        (await localizationService.GetResourceAsync(DESCRIPTION_NAME, _czech.Id)).Should().Be(czech[DESCRIPTION_NAME]);
        czech[DESCRIPTION_NAME].Should().NotBe(english[DESCRIPTION_NAME]);
    }

    [Test]
    public async Task MessageTemplateOfTheAlertsComesWithInstallAndUpdateAndGoesWithUninstall()
    {
        var messageTemplateService = GetService<Nop.Services.Messages.IMessageTemplateService>();

        await NewPlugin().InstallAsync();
        var template = (await messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Should().ContainSingle().Subject;
        template.IsActive.Should().BeTrue();
        (await GetService<ILocalizationService>().GetLocalizedAsync(template, entity => entity.Subject, _czech.Id)).Should().Contain("Upozornění GoPay");

        //a shop that has an older version gets the template with the update; an edited one stays
        await messageTemplateService.DeleteMessageTemplateAsync(template);
        await NewPlugin().UpdateAsync("0.2.0", "0.3.0");
        template = (await messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Should().ContainSingle().Subject;
        template.Subject = "My own subject";
        await messageTemplateService.UpdateMessageTemplateAsync(template);
        await NewPlugin().UpdateAsync("0.3.0", "0.4.0");
        (await messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Should().ContainSingle()
            .Which.Subject.Should().Be("My own subject");

        await NewPlugin().UninstallAsync();
        (await messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Should().BeEmpty();
    }

    [Test]
    public async Task InstallNamesThePaymentOptionInEnglishAndInCzech()
    {
        await NewPlugin().InstallAsync();

        //nopCommerce reads the name of a payment option the way its checkout, order page and e-mails do
        var localizationService = GetService<ILocalizationService>();
        var plugin = await GetService<IPaymentPluginManager>().LoadPluginBySystemNameAsync(GoPayDefaults.SystemName);
        (await localizationService.GetLocalizedFriendlyNameAsync(plugin, _english.Id, false)).Should().Be("GoPay");
        (await localizationService.GetLocalizedFriendlyNameAsync(plugin, _czech.Id, false)).Should().Be("GoPay");
    }

    [Test]
    public async Task UninstallRemovesTheNameOfThePaymentOptionAndNoNameOfAnotherPlugin()
    {
        var localizationService = GetService<ILocalizationService>();
        var otherName = $"{GoPayDefaults.FriendlyNameLocaleResource}Other";
        await localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string> { [otherName] = "Other payment" }, _english.Id);
        try
        {
            await NewPlugin().InstallAsync();

            await NewPlugin().UninstallAsync();

            var plugin = await GetService<IPaymentPluginManager>().LoadPluginBySystemNameAsync(GoPayDefaults.SystemName);
            (await localizationService.GetLocalizedFriendlyNameAsync(plugin, _english.Id, false)).Should().BeEmpty();
            (await localizationService.GetLocalizedFriendlyNameAsync(plugin, _czech.Id, false)).Should().BeEmpty();
            (await localizationService.GetLocaleStringResourceByNameAsync(otherName, _english.Id, false)).Should().NotBeNull();
        }
        finally
        {
            await localizationService.DeleteLocaleResourceAsync(otherName);
        }
    }

    [Test]
    public async Task UpdateDoesNotBringBackANameOfThePaymentOptionTheMerchantRemoved()
    {
        await NewPlugin().InstallAsync();

        //the "Edit" window of the plugin deletes the name of a language when its field is left empty
        var localizationService = GetService<ILocalizationService>();
        var plugin = await GetService<IPaymentPluginManager>().LoadPluginBySystemNameAsync(GoPayDefaults.SystemName);
        await localizationService.SaveLocalizedFriendlyNameAsync(plugin, _czech.Id, null);

        await NewPlugin().UpdateAsync("0.1.0", "0.2.0");

        (await localizationService.GetLocalizedFriendlyNameAsync(plugin, _czech.Id, false)).Should().BeEmpty();
        (await localizationService.GetLocalizedFriendlyNameAsync(plugin, _czech.Id)).Should().Be("GoPay", "the name of plugin.json is shown");
    }

    [Test]
    public async Task UpdateWritesBackTheFriendlyNameTheUploadReplaced()
    {
        //nopCommerce keeps the friendly name only in plugin.json, and the upload of a newer version replaces the plugin folder
        var folder = Directory.CreateTempSubdirectory("gopay-plugin-").FullName;
        var file = Path.Combine(folder, "plugin.json");
        var descriptor = Singleton<IPluginsInfo>.Instance.PluginDescriptors.Single().pluginDescriptor;
        try
        {
            descriptor.OriginalAssemblyFile = Path.Combine(folder, "Nop.Plugin.Payments.GoPay.dll");
            await File.WriteAllTextAsync(file, "{}");
            descriptor.Save();
            await descriptor.Instance<GoPayPaymentMethod>().InstallAsync();

            //the "Edit" window of the plugin or the list of payment methods
            descriptor.FriendlyName = "Pay by card";
            descriptor.Save();
            await new GoPayTestContext(ServiceProvider).Create<EventConsumer>().HandleEventAsync(new PluginUpdatedEvent(descriptor));

            //the restart after the upload: plugin.json of the zip, then the update
            descriptor.FriendlyName = "GoPay";
            descriptor.Save();
            await descriptor.Instance<GoPayPaymentMethod>().UpdateAsync("1.0.0", "1.1.0");

            descriptor.FriendlyName.Should().Be("Pay by card");
            PluginDescriptor.GetPluginDescriptorFromText(await File.ReadAllTextAsync(file)).FriendlyName.Should().Be("Pay by card");

            await descriptor.Instance<GoPayPaymentMethod>().UninstallAsync();
            (await GetService<ISettingService>().GetSettingAsync(GoPayDefaults.FriendlyNameSettingKey)).Should().BeNull();
        }
        finally
        {
            descriptor.OriginalAssemblyFile = null;
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public async Task TextForTheMerchantIsInTheDefaultLanguageOfTheStore()
    {
        await NewPlugin().InstallAsync();
        var localeService = Get<GoPayLocaleService>();
        var storeService = GetService<IStoreService>();
        var store = (await storeService.GetAllStoresAsync()).First();

        (await localeService.GetMerchantTextAsync(DESCRIPTION_NAME, store.Id)).Should().Be(GoPayLocaleService.LoadResources("en")[DESCRIPTION_NAME]);

        store.DefaultLanguageId = _czech.Id;
        await storeService.UpdateStoreAsync(store);
        try
        {
            (await localeService.GetMerchantTextAsync(DESCRIPTION_NAME, store.Id)).Should().Be(GoPayLocaleService.LoadResources("cs")[DESCRIPTION_NAME]);
        }
        finally
        {
            store.DefaultLanguageId = 0;
            await storeService.UpdateStoreAsync(store);
        }

        (await localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.NoSuchText", store.Id)).Should().Be("Plugins.Payments.GoPay.NoSuchText");
    }

    [Test]
    public async Task InstallAddsTheEventLogTaskOnce()
    {
        await NewPlugin().InstallAsync();
        await NewPlugin().InstallAsync();

        var tasks = (await GetService<IScheduleTaskService>().GetAllTasksAsync(true))
            .Where(task => task.Type == GoPayDefaults.EventLogTask.Type)
            .ToList();
        tasks.Should().ContainSingle();
        tasks[0].Name.Should().Be("Read event log (GoPay plugin)");
        tasks[0].Seconds.Should().Be(GoPayDefaults.EventLogTaskPeriod);
        tasks[0].Enabled.Should().BeTrue();
        tasks[0].StopOnError.Should().BeFalse();
    }

    [Test]
    public async Task InstallActivatesThePluginAsWidgetButNotAsPaymentMethod()
    {
        await NewPlugin().InstallAsync();

        GetService<WidgetSettings>().ActiveWidgetSystemNames.Should().Contain(GoPayDefaults.SystemName);
        GetService<PaymentSettings>().ActivePaymentMethodSystemNames.Should().NotContain(GoPayDefaults.SystemName);
    }

    [Test]
    public async Task WidgetSwitchedOffByTheEditWindowIsSwitchedOnAgain()
    {
        //the window has one box for the payment option and the widget: saving it while the option is not active yet switches the widget off
        await NewPlugin().InstallAsync();
        await SwitchWidgetOffAsync();
        var consumer = new GoPayTestContext(ServiceProvider).Create<EventConsumer>();

        await consumer.HandleEventAsync(new PluginUpdatedEvent(new PluginDescriptor { SystemName = "Widgets.NivoSlider", Installed = true }));
        GetService<WidgetSettings>().ActiveWidgetSystemNames.Should().NotContain(GoPayDefaults.SystemName, "another plugin is none of the plugin's business");

        await consumer.HandleEventAsync(new PluginUpdatedEvent(new PluginDescriptor { SystemName = GoPayDefaults.SystemName, Installed = true }));
        await consumer.HandleEventAsync(new PluginUpdatedEvent(new PluginDescriptor { SystemName = GoPayDefaults.SystemName, Installed = true }));

        GetService<WidgetSettings>().ActiveWidgetSystemNames.Where(name => name == GoPayDefaults.SystemName).Should().ContainSingle();
        GetService<PaymentSettings>().ActivePaymentMethodSystemNames.Should().NotContain(GoPayDefaults.SystemName, "activating the payment option is the merchant's step");
    }

    [Test]
    public async Task UpdateSwitchesTheWidgetOnAgain()
    {
        await NewPlugin().InstallAsync();
        await SwitchWidgetOffAsync();

        await NewPlugin().UpdateAsync("1.0.0", "1.1.0");

        GetService<WidgetSettings>().ActiveWidgetSystemNames.Should().Contain(GoPayDefaults.SystemName);
    }

    [Test]
    public async Task LanguageAddedAfterThePluginGetsItsTexts()
    {
        await NewPlugin().InstallAsync();
        var languageService = GetService<ILanguageService>();
        var slovak = new Language { Name = "Slovenčina", LanguageCulture = "sk-SK", UniqueSeoCode = "sk", Published = true, DisplayOrder = 3 };
        await languageService.InsertLanguageAsync(slovak);
        try
        {
            await new GoPayTestContext(ServiceProvider).Create<EventConsumer>().HandleEventAsync(new EntityInsertedEvent<Language>(slovak));

            (await GetService<ILocalizationService>().GetResourceAsync(DESCRIPTION_NAME, slovak.Id)).Should().Be(GoPayLocaleService.LoadResources("en")[DESCRIPTION_NAME]);
        }
        finally
        {
            await languageService.DeleteLanguageAsync(slovak);
        }
    }

    [Test]
    public async Task UninstallLeavesNoSettingNoTextNoTaskAndKeepsTheTables()
    {
        await NewPlugin().InstallAsync();

        //what a merchant does afterwards: activates the payment option, overrides a setting for a store
        var settingService = GetService<ISettingService>();
        var paymentSettings = GetService<PaymentSettings>();
        paymentSettings.ActivePaymentMethodSystemNames.Add(GoPayDefaults.SystemName);
        await settingService.SaveSettingAsync(paymentSettings);
        await SaveSettingsAsync(new GoPaySettings { TestGoId = "8123456789", UseProduction = true }, storeId: 1);
        await GetService<IRepository<GoPayPayment>>().InsertAsync(new GoPayPayment
        {
            OrderId = 1,
            GoPayPaymentId = "300000001",
            GoId = "8123456789",
            CurrencyCode = "CZK",
            Rate = 1,
            OrderNumber = "1",
            State = GoPayDefaults.PaymentState.PAID,
            CreatedOnUtc = DateTime.UtcNow
        });

        await NewPlugin().UninstallAsync();

        (await GetPluginSettingsAsync()).Should().BeEmpty("no setting of the plugin stays, shared or of a store");
        (await GetPluginResourcesAsync()).Should().BeEmpty("no text of the plugin stays in any language");
        (await GetService<IScheduleTaskService>().GetTaskByTypeAsync(GoPayDefaults.EventLogTask.Type)).Should().BeNull();
        GetService<WidgetSettings>().ActiveWidgetSystemNames.Should().NotContain(GoPayDefaults.SystemName);
        GetService<PaymentSettings>().ActivePaymentMethodSystemNames.Should().NotContain(GoPayDefaults.SystemName);
        (await GetService<IRepository<GoPayPayment>>().Table.CountAsync()).Should().Be(1, "the payment records are kept");
    }

    [Test]
    public async Task UpdateKeepsSettingsAndPaymentRecordsAndASettingOfTheNewVersionHasItsDefault()
    {
        await NewPlugin().InstallAsync();

        //the shop as an older version left it: configured, with a payment, without the settings that came later
        await SaveSettingsAsync(new GoPaySettings { TestGoId = "8123456789", AcceptedCurrencyCodes = new() { "CZK", "EUR" }, AdditionalFee = 12.5M });
        await SaveSettingsAsync(new GoPaySettings { TestGoId = "8987654321", UseProduction = true }, storeId: 1);
        var settingRepository = GetService<IRepository<Setting>>();
        var laterSettings = new[] { nameof(GoPaySettings.AlertEmailEnabled), nameof(GoPaySettings.Logo), nameof(GoPaySettings.PaymentMethodLogos) }
            .Select(name => $"{nameof(GoPaySettings)}.{name}".ToLowerInvariant()).ToList();
        await settingRepository.DeleteAsync(setting => laterSettings.Contains(setting.Name.ToLower()));
        await GetService<ISettingService>().ClearCacheAsync();
        var paymentRepository = GetService<IRepository<GoPayPayment>>();
        var paymentCount = await paymentRepository.Table.CountAsync();
        await paymentRepository.InsertAsync(new GoPayPayment
        {
            OrderId = 1,
            GoPayPaymentId = "300000002",
            GoId = "8123456789",
            CurrencyCode = "CZK",
            Rate = 1,
            OrderNumber = "1",
            State = GoPayDefaults.PaymentState.PAID,
            CreatedOnUtc = DateTime.UtcNow
        });

        await NewPlugin().UpdateAsync("0.1.0", "1.0.0");

        var settings = await Get<GoPaySettingsProvider>().GetSettingsAsync(0);
        settings.TestGoId.Should().Be("8123456789");
        settings.AcceptedCurrencyCodes.Should().Equal("CZK", "EUR");
        settings.AdditionalFee.Should().Be(12.5M);
        settings.AlertEmailEnabled.Should().BeTrue("a setting the shop does not have yet is read with its default");
        settings.Logo.Should().Be(default(GoPayLogo));
        settings.PaymentMethodLogos.Should().Equal(GoPayPaymentMethodLogo.VISA, GoPayPaymentMethodLogo.MASTERCARD);
        var storeSettings = await Get<GoPaySettingsProvider>().GetSettingsAsync(1);
        storeSettings.TestGoId.Should().Be("8987654321");
        storeSettings.UseProduction.Should().BeTrue();
        (await paymentRepository.Table.CountAsync()).Should().Be(paymentCount + 1);
    }

    [Test]
    public async Task UpdateAddsMissingTextsAndKeepsEditedOnes()
    {
        await NewPlugin().InstallAsync();

        //the merchant edited the English text; the Czech one is missing, as a text added by a newer version would be
        var localizationService = GetService<ILocalizationService>();
        var edited = await localizationService.GetLocaleStringResourceByNameAsync(DESCRIPTION_NAME, _english.Id, false);
        edited.ResourceValue = "Pay online";
        await localizationService.UpdateLocaleStringResourceAsync(edited);
        await localizationService.DeleteLocaleStringResourceAsync(
            await localizationService.GetLocaleStringResourceByNameAsync(DESCRIPTION_NAME, _czech.Id, false));

        await NewPlugin().UpdateAsync("0.1.0", "0.2.0");

        (await localizationService.GetResourceAsync(DESCRIPTION_NAME, _english.Id)).Should().Be("Pay online");
        (await localizationService.GetResourceAsync(DESCRIPTION_NAME, _czech.Id)).Should().Be(GoPayLocaleService.LoadResources("cs")[DESCRIPTION_NAME]);
        (await GetPluginResourcesAsync(_english.Id)).Should().HaveCount(GoPayLocaleService.LoadResources("en").Count);
    }
}
