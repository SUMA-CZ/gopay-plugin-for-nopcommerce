using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Messages;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Alerts;

/// <summary>
/// The e-mail and the SMS of an alert (ALR-2, ALR-3, ALR-4): made from the message template of the plugin, sent to the
/// configured address or number, switched by the settings of the store, and never in the way of the system log or of each other
/// </summary>
[TestFixture]
public class AlertChannelTests : GoPayTest
{
    private const string GOPAY_DETAILS = "HTTP 409, CONFLICT, Operation not allowed";

    private string _sentence;
    private Mock<ISmsProvider> _smsProvider;
    private List<(string Phone, string Text)> _sms;

    [SetUp]
    public async Task SetUpAsync()
    {
        //e-mails are found by a sentence no other test writes
        _sentence = $"Alert sentence {Guid.NewGuid():N} with <b>markup</b>.";
        _sms = new List<(string, string)>();
        _smsProvider = new Mock<ISmsProvider>();
        _smsProvider.Setup(provider => provider.SendSmsAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string phone, string text) => _sms.Add((phone, text)))
            .ReturnsAsync(true);

        await GetService<ILogger>().ClearLogAsync();
        //not with the context of the test: a test replaces services of the alert before it builds it
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().InstallAsync();
        await new GoPayTestContext(ServiceProvider).Get<GoPayAlertMessageService>().InstallTemplateAsync();
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        await new GoPayTestContext(ServiceProvider).Get<GoPayAlertMessageService>().UninstallTemplateAsync();
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().UninstallAsync();
    }

    private void UseSmsProvider(ISmsProvider provider)
    {
        var smsPluginManager = new Mock<ISmsPluginManager>();
        smsPluginManager.Setup(manager => manager.LoadPrimaryPluginAsync(null, It.IsAny<int>())).ReturnsAsync(provider);
        Context.Use(smsPluginManager.Object);
    }

    private async Task<IList<QueuedEmail>> GetAlertEmailsAsync()
    {
        //the sentence is HTML-encoded in the body
        var marker = _sentence[..(_sentence.IndexOf(" with", StringComparison.Ordinal))];

        return (await GetQueuedEmailsAsync()).Where(email => email.Body.Contains(marker)).ToList();
    }

    private async Task RaiseAsync(Order order, string alertCode = GoPayDefaults.AlertCode.SECOND_PAYMENT, string goPayPaymentId = "300000001")
    {
        await Get<GoPayAlertService>().RaiseAsync(alertCode, new GoPayAlertContext
        {
            Message = _sentence,
            Order = order,
            GoPayPaymentId = goPayPaymentId,
            GoPayDetails = GOPAY_DETAILS
        });
    }

    private static async Task<IList<string>> GetLogAsync()
    {
        return (await GetService<ILogger>().GetAllLogsAsync()).OrderBy(log => log.Id).Select(log => log.ShortMessage).ToList();
    }

    #region E-mail

    [Test]
    public async Task AlertIsQueuedAsAnEmailToTheConfiguredAddress()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = " alerts@example.com " });
        var order = await CreateOrderAsync();
        var store = await GetService<IStoreService>().GetStoreByIdAsync(order.StoreId);

        await RaiseAsync(order);

        var email = (await GetAlertEmailsAsync()).Should().ContainSingle().Subject;
        email.To.Should().Be("alerts@example.com");
        email.Subject.Should().Be($"{store.Name}. GoPay alert: second-payment");
        email.Body.Should().Contain("with &lt;b&gt;markup&lt;/b&gt;.", "what GoPay or a customer wrote never becomes markup of the e-mail")
            .And.Contain($"Store: {store.Name} (ID {store.Id})")
            .And.Contain($"Order: {order.CustomOrderNumber} (ID {order.Id})")
            .And.Contain("GoPay payment: 300000001")
            .And.Contain($"GoPay: {GOPAY_DETAILS}");
        email.Priority.Should().Be(QueuedEmailPriority.High);
        (await GetLogAsync()).Should().ContainSingle().Which.Should().StartWith("[GoPay] Alert [second-payment]: ");
    }

    [Test]
    public async Task WithoutAnAddressTheAlertGoesToTheDefaultEmailAccountOfTheShop()
    {
        await SaveSettingsAsync(new GoPaySettings());
        var emailAccount = await GetService<IEmailAccountService>().GetEmailAccountByIdAsync(GetService<EmailAccountSettings>().DefaultEmailAccountId);

        await RaiseAsync(await CreateOrderAsync());

        (await GetAlertEmailsAsync()).Should().ContainSingle().Which.To.Should().Be(emailAccount.Email);
    }

    [Test]
    public async Task WithoutAnAddressTheAlertGoesToTheDefaultEmailAccountAlsoWhenThatChangedAfterTheInstallation()
    {
        //the message template keeps the e-mail account that was the default one when the plugin was installed
        await SaveSettingsAsync(new GoPaySettings());
        var settingService = GetService<ISettingService>();
        var emailAccountService = GetService<IEmailAccountService>();
        var emailAccountSettings = await settingService.LoadSettingAsync<EmailAccountSettings>();
        var defaultEmailAccountId = emailAccountSettings.DefaultEmailAccountId;
        var emailAccount = new EmailAccount { Email = "owner@example.com", DisplayName = "Owner", Host = "localhost", Port = 25, Username = "owner", Password = "secret" };
        await emailAccountService.InsertEmailAccountAsync(emailAccount);
        try
        {
            emailAccountSettings.DefaultEmailAccountId = emailAccount.Id;
            await settingService.SaveSettingAsync(emailAccountSettings);

            await RaiseAsync(await CreateOrderAsync());

            (await GetAlertEmailsAsync()).Should().ContainSingle().Which.To.Should().Be("owner@example.com");
        }
        finally
        {
            emailAccountSettings.DefaultEmailAccountId = defaultEmailAccountId;
            await settingService.SaveSettingAsync(emailAccountSettings);
            await emailAccountService.DeleteEmailAccountAsync(emailAccount);
        }
    }

    [Test]
    public async Task NoEmailWhenEmailAlertsAreSwitchedOff()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailEnabled = false, AlertEmailAddress = "alerts@example.com" });

        await RaiseAsync(await CreateOrderAsync());

        (await GetAlertEmailsAsync()).Should().BeEmpty();
        (await GetLogAsync()).Should().ContainSingle("the system log always gets the alert");
    }

    [Test]
    public async Task NoEmailWhenTheMerchantSwitchedTheTemplateOff()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "alerts@example.com" });
        await SetMessageTemplateActiveAsync(GoPayDefaults.AlertMessageTemplateName, false);

        await RaiseAsync(await CreateOrderAsync());

        (await GetAlertEmailsAsync()).Should().BeEmpty();
        (await GetLogAsync()).Should().ContainSingle();
    }

    [Test]
    public async Task OccurrenceThatDoesNotAlertSendsNothing()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "alerts@example.com", AlertSmsEnabled = true, AlertSmsPhoneNumber = "+420123456789" });
        UseSmsProvider(_smsProvider.Object);
        var order = await CreateOrderAsync();

        await RaiseAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, null);
        await RaiseAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, null);

        (await GetAlertEmailsAsync()).Should().BeEmpty();
        _sms.Should().BeEmpty();

        await RaiseAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, null);
        await RaiseAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, null);

        (await GetAlertEmailsAsync()).Should().ContainSingle("three failures alert once");
        _sms.Should().ContainSingle();
    }

    [Test]
    public async Task SettingsOfTheStoreOfTheOrderDecide()
    {
        var order = await CreateOrderAsync();
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "all@example.com" });
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "store@example.com" }, order.StoreId);

        await RaiseAsync(order);

        (await GetAlertEmailsAsync()).Should().ContainSingle().Which.To.Should().Be("store@example.com");
    }

    #endregion

    #region SMS

    [Test]
    public async Task AlertIsSentAsAShortSmsWithoutPersonalData()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailEnabled = false, AlertSmsEnabled = true, AlertSmsPhoneNumber = " +420123456789 " });
        UseSmsProvider(_smsProvider.Object);
        var order = await CreateOrderAsync();
        var store = await GetService<IStoreService>().GetStoreByIdAsync(order.StoreId);

        await RaiseAsync(order);

        var sms = _sms.Should().ContainSingle().Subject;
        sms.Phone.Should().Be("+420123456789");
        sms.Text.Should().Be($"GoPay alert [second-payment], store {store.Name}, order {order.CustomOrderNumber}. See the system log of the shop.");
        sms.Text.Should().NotContain(_sentence).And.NotContain(GOPAY_DETAILS);
        sms.Text.Length.Should().BeLessThan(160);
    }

    [Test]
    public async Task NoSmsWhenSmsAlertsAreOffOrHaveNoNumber()
    {
        UseSmsProvider(_smsProvider.Object);
        var order = await CreateOrderAsync();

        await SaveSettingsAsync(new GoPaySettings { AlertSmsEnabled = false, AlertSmsPhoneNumber = "+420123456789" });
        await RaiseAsync(order);
        await SaveSettingsAsync(new GoPaySettings { AlertSmsEnabled = true, AlertSmsPhoneNumber = " " });
        await RaiseAsync(order, goPayPaymentId: "300000002");

        _sms.Should().BeEmpty();
    }

    [Test]
    public async Task WithoutAnActiveSmsProviderNothingIsSentAndNothingFails()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "alerts@example.com", AlertSmsEnabled = true, AlertSmsPhoneNumber = "+420123456789" });
        UseSmsProvider(null);

        await RaiseAsync(await CreateOrderAsync());

        (await GetLogAsync()).Should().ContainSingle("no provider is not a failure").Which.Should().StartWith("[GoPay] Alert [");
        (await GetAlertEmailsAsync()).Should().ContainSingle();
    }

    #endregion

    #region A channel that fails

    [Test]
    public async Task SmsProviderThatThrowsStopsNeitherTheLogNorTheEmail()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "alerts@example.com", AlertSmsEnabled = true, AlertSmsPhoneNumber = "+420123456789" });
        _smsProvider.Setup(provider => provider.SendSmsAsync(It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("no credit"));
        UseSmsProvider(_smsProvider.Object);

        await FluentActions.Awaiting(async () => await RaiseAsync(await CreateOrderAsync())).Should().NotThrowAsync();

        (await GetAlertEmailsAsync()).Should().ContainSingle();
        var log = await GetLogAsync();
        log.Should().HaveCount(2);
        log[0].Should().StartWith("[GoPay] Alert [second-payment]: ");
        log[1].Should().Be("[GoPay] The alert 'second-payment' could not be sent by SMS. no credit");
    }

    [Test]
    public async Task SmsTheProviderDidNotSendIsLogged()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "alerts@example.com", AlertSmsEnabled = true, AlertSmsPhoneNumber = "+420123456789" });
        _smsProvider.Setup(provider => provider.SendSmsAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(false);
        UseSmsProvider(_smsProvider.Object);

        await RaiseAsync(await CreateOrderAsync());

        var log = await GetLogAsync();
        log.Should().HaveCount(2);
        log[1].Should().Be("[GoPay] The alert 'second-payment' could not be sent by SMS. The SMS provider did not send the message.");
    }

    [Test]
    public async Task EmailThatCannotBeQueuedStopsNeitherTheLogNorTheSms()
    {
        await SaveSettingsAsync(new GoPaySettings { AlertEmailAddress = "alerts@example.com", AlertSmsEnabled = true, AlertSmsPhoneNumber = "+420123456789" });
        UseSmsProvider(_smsProvider.Object);
        var workflowMessageService = new Mock<IWorkflowMessageService>();
        workflowMessageService.Setup(service => service.EnsureLanguageIsActiveAsync(It.IsAny<int>(), It.IsAny<int>())).ThrowsAsync(new InvalidOperationException("no queue"));
        Context.Use(workflowMessageService.Object);

        await FluentActions.Awaiting(async () => await RaiseAsync(await CreateOrderAsync())).Should().NotThrowAsync();

        _sms.Should().ContainSingle();
        var log = await GetLogAsync();
        log.Should().HaveCount(2);
        log[0].Should().StartWith("[GoPay] Alert [second-payment]: ");
        log[1].Should().Be("[GoPay] The alert 'second-payment' could not be sent by e-mail. no queue");
    }

    #endregion

    #region Message template

    [Test]
    public async Task TemplateIsInstalledOnceAndAnEditedOneStays()
    {
        var messageTemplateService = GetService<IMessageTemplateService>();
        var template = (await messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Should().ContainSingle().Subject;
        template.IsActive.Should().BeTrue();
        template.Subject.Should().Contain("%GoPay.AlertCode%");
        template.Body.Should().Contain("%GoPay.AlertMessage%").And.Contain("%GoPay.AlertStore%").And.Contain("%GoPay.AlertOrder%")
            .And.Contain("%GoPay.AlertPaymentId%").And.Contain("%GoPay.AlertDetails%");

        template.Subject = "My own subject";
        await messageTemplateService.UpdateMessageTemplateAsync(template);
        await Get<GoPayAlertMessageService>().InstallTemplateAsync();

        (await messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Should().ContainSingle()
            .Which.Subject.Should().Be("My own subject");

        await Get<GoPayAlertMessageService>().UninstallTemplateAsync();

        (await messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Should().BeEmpty();
    }

    [Test]
    public async Task CzechLanguageGetsTheCzechTemplate()
    {
        await Get<GoPayAlertMessageService>().UninstallTemplateAsync();
        var languageService = GetService<ILanguageService>();
        var czech = new Nop.Core.Domain.Localization.Language { Name = "Čeština", LanguageCulture = "cs-CZ", UniqueSeoCode = "cs", Published = true, DisplayOrder = 99 };
        await languageService.InsertLanguageAsync(czech);
        try
        {
            await Get<GoPayAlertMessageService>().InstallTemplateAsync();

            var template = (await GetService<IMessageTemplateService>().GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Single();
            var localizationService = GetService<ILocalizationService>();
            (await localizationService.GetLocalizedAsync(template, entity => entity.Subject, czech.Id)).Should().Contain("Upozornění GoPay");
            (await localizationService.GetLocalizedAsync(template, entity => entity.Body, czech.Id)).Should().Contain("Objednávka: %GoPay.AlertOrder%");
            template.Subject.Should().Contain("GoPay alert");
        }
        finally
        {
            await Get<GoPayAlertMessageService>().UninstallTemplateAsync();
            await languageService.DeleteLanguageAsync(czech);
        }
    }

    [Test]
    public void TemplateEditPageListsTheTokensOfTheAlert()
    {
        var eventMessage = new AdditionalTokensAddedEvent();
        eventMessage.MessageTemplate = new MessageTemplate { Name = GoPayDefaults.AlertMessageTemplateName };
        var other = new AdditionalTokensAddedEvent();
        other.MessageTemplate = new MessageTemplate { Name = "OrderPaid.CustomerNotification" };

        new GoPayAlertTokensConsumer().HandleEventAsync(eventMessage);
        new GoPayAlertTokensConsumer().HandleEventAsync(other);

        eventMessage.AdditionalTokens.Should().BeEquivalentTo("%GoPay.AlertCode%", "%GoPay.AlertMessage%", "%GoPay.AlertStore%", "%GoPay.AlertOrder%",
            "%GoPay.AlertPaymentId%", "%GoPay.AlertDetails%");
        other.AdditionalTokens.Should().BeEmpty();
    }

    #endregion
}
