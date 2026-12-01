using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Stores;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Configuration;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Configuration;

/// <summary>
/// The settings provider: settings of an explicit store and the credentials made of them
/// </summary>
[TestFixture]
public class SettingsProviderTests : GoPayTest
{
    private const int FIRST_STORE_ID = 1;
    private const int SECOND_STORE_ID = 2;
    private const string GO_ID = "8123456789";
    private const string OTHER_GO_ID = "8111111111";
    private const string PRODUCTION_GO_ID = "8987654321";

    private GoPaySettingsProvider _settingsProvider;

    [SetUp]
    public void SetUp()
    {
        //two stores; the settings need no store rows
        var storeService = new Mock<IStoreService>();
        storeService.Setup(service => service.GetAllStoresAsync())
            .ReturnsAsync(new List<Store> { new() { Id = FIRST_STORE_ID }, new() { Id = SECOND_STORE_ID } });
        Context.Use(storeService.Object);

        _settingsProvider = Get<GoPaySettingsProvider>();
    }

    private static GoPaySettings NewSettings(string testGoId = GO_ID, string productionGoId = null, bool useProduction = false, string clientId = "client")
    {
        return new GoPaySettings
        {
            UseProduction = useProduction,
            TestGoId = testGoId,
            TestClientId = testGoId is null ? null : clientId,
            TestClientSecret = testGoId is null ? null : $"secret of {testGoId}",
            ProductionGoId = productionGoId,
            ProductionClientId = productionGoId is null ? null : clientId,
            ProductionClientSecret = productionGoId is null ? null : $"secret of {productionGoId}"
        };
    }

    #region Settings of a store

    [Test]
    public async Task SettingsOfAStoreAreItsOwnValuesWithTheSharedOnesBehindThem()
    {
        await SaveSettingsAsync(NewSettings());
        var settingService = GetService<ISettingService>();
        await settingService.SaveSettingOverridablePerStoreAsync(new GoPaySettings { UseProduction = true }, settings => settings.UseProduction, true, SECOND_STORE_ID);
        await settingService.SaveSettingOverridablePerStoreAsync(new GoPaySettings { AcceptedCurrencyCodes = ["EUR"] }, settings => settings.AcceptedCurrencyCodes, true, SECOND_STORE_ID);

        var shared = await _settingsProvider.GetSettingsAsync(0);
        shared.UseProduction.Should().BeFalse();
        shared.AcceptedCurrencyCodes.Should().BeEmpty();

        var first = await _settingsProvider.GetSettingsAsync(FIRST_STORE_ID);
        first.UseProduction.Should().BeFalse();
        first.TestGoId.Should().Be(GO_ID);

        var second = await _settingsProvider.GetSettingsAsync(SECOND_STORE_ID);
        second.UseProduction.Should().BeTrue();
        second.AcceptedCurrencyCodes.Should().Equal("EUR");
        second.TestGoId.Should().Be(GO_ID, "a value that is not overridden for the store is the shared one");
    }

    [Test]
    public async Task EveryCallLoadsTheSettingsAnew()
    {
        await SaveSettingsAsync(NewSettings());

        var settings = await _settingsProvider.GetSettingsAsync(0);
        settings.TestGoId = "changed in memory";

        (await _settingsProvider.GetSettingsAsync(0)).TestGoId.Should().Be(GO_ID);
    }

    #endregion

    #region Credentials of an environment

    [Test]
    public void CredentialsOfAnEnvironmentNeedAllThreeValues()
    {
        var settings = NewSettings(productionGoId: PRODUCTION_GO_ID);
        settings.ProductionClientSecret = " ";

        var credentials = _settingsProvider.GetCredentials(settings, false);
        credentials.IsProduction.Should().BeFalse();
        credentials.GoId.Should().Be(GO_ID);
        credentials.ClientId.Should().Be("client");
        credentials.ClientSecret.Should().Be($"secret of {GO_ID}");
        _settingsProvider.GetCredentials(settings, true).Should().BeNull();
    }

    [Test]
    public void ActiveCredentialsFollowTheProductionSwitch()
    {
        var settings = NewSettings(productionGoId: PRODUCTION_GO_ID);

        _settingsProvider.GetActiveCredentials(settings).AccountKey.Should().Be($"test:{GO_ID}");

        settings.UseProduction = true;
        _settingsProvider.GetActiveCredentials(settings).AccountKey.Should().Be($"production:{PRODUCTION_GO_ID}");

        settings.ProductionClientId = null;
        _settingsProvider.GetActiveCredentials(settings).Should().BeNull("the active environment is not configured, the other one does not stand in");
    }

    #endregion

    #region Credentials of an existing payment

    [Test]
    public async Task PaymentKeepsTheCredentialsOfItsEnvironmentAfterTheSwitchToProduction()
    {
        await SaveSettingsAsync(NewSettings(productionGoId: PRODUCTION_GO_ID, useProduction: true));

        var credentials = await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, GO_ID);

        credentials.IsProduction.Should().BeFalse();
        credentials.AccountKey.Should().Be($"test:{GO_ID}");
        credentials.ClientSecret.Should().Be($"secret of {GO_ID}");
    }

    [Test]
    public async Task PaymentGetsNoCredentialsOnceItsGoIdIsNoLongerStored()
    {
        await SaveSettingsAsync(NewSettings(testGoId: OTHER_GO_ID, productionGoId: GO_ID));

        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, GO_ID)).Should().BeNull("the GoID is stored for the other environment only");
        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, true, OTHER_GO_ID)).Should().BeNull();
        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, null)).Should().BeNull();
        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, " ")).Should().BeNull();
    }

    [Test]
    public async Task PaymentGetsNoCredentialsWhileTheyAreIncomplete()
    {
        var settings = NewSettings();
        settings.TestClientSecret = null;
        await SaveSettingsAsync(settings);

        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, GO_ID)).Should().BeNull();
    }

    [Test]
    public async Task CredentialsOfTheStoreOfTheOrderComeFirst()
    {
        await SaveSettingsAsync(NewSettings(clientId: "shared client"));
        await SaveSettingsAsync(NewSettings(clientId: "client of the first store"), FIRST_STORE_ID);
        await SaveSettingsAsync(NewSettings(clientId: "client of the second store"), SECOND_STORE_ID);

        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, GO_ID)).ClientId.Should().Be("client of the first store");
        (await _settingsProvider.GetCredentialsAsync(SECOND_STORE_ID, false, $" {GO_ID} ")).ClientId.Should().Be("client of the second store");
    }

    [Test]
    public async Task CredentialsAreFoundInTheSettingsOfAnotherStoreOrInTheSharedOnes()
    {
        await SaveSettingsAsync(NewSettings(testGoId: PRODUCTION_GO_ID, clientId: "shared client"));
        await SaveSettingsAsync(NewSettings(testGoId: OTHER_GO_ID), FIRST_STORE_ID);
        await SaveSettingsAsync(NewSettings(clientId: "client of the second store"), SECOND_STORE_ID);

        //the first store changed its GoID after the payment was created
        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, GO_ID)).ClientId.Should().Be("client of the second store");
        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, PRODUCTION_GO_ID)).ClientId.Should().Be("shared client");

        //a store that does not exist any more has the shared values
        (await _settingsProvider.GetCredentialsAsync(99, false, PRODUCTION_GO_ID)).ClientId.Should().Be("shared client");
    }

    [Test]
    public async Task CredentialsCarryTheDebugLogSwitchOfTheirStore()
    {
        var settings = NewSettings();
        settings.DebugLog = true;
        await SaveSettingsAsync(settings, FIRST_STORE_ID);
        await SaveSettingsAsync(NewSettings(), SECOND_STORE_ID);

        (await _settingsProvider.GetCredentialsAsync(FIRST_STORE_ID, false, GO_ID)).RecordContent.Should().BeTrue();
        (await _settingsProvider.GetCredentialsAsync(SECOND_STORE_ID, false, GO_ID)).RecordContent.Should().BeFalse();
    }

    #endregion

    #region Credentials of all accounts

    [Test]
    public async Task NoAccountsWhileNothingIsConfigured()
    {
        (await _settingsProvider.GetAllCredentialsAsync()).Should().BeEmpty();
        (await _settingsProvider.GetAllCredentialsAsync(true)).Should().BeEmpty();
    }

    [Test]
    public async Task EveryAccountIsListedOnce()
    {
        await SaveSettingsAsync(NewSettings(productionGoId: PRODUCTION_GO_ID));
        await SaveSettingsAsync(NewSettings(testGoId: OTHER_GO_ID, productionGoId: PRODUCTION_GO_ID, useProduction: true), SECOND_STORE_ID);

        var accounts = await _settingsProvider.GetAllCredentialsAsync();

        accounts.Select(credentials => credentials.AccountKey).Should().BeEquivalentTo(
            $"test:{GO_ID}", $"production:{PRODUCTION_GO_ID}", $"test:{OTHER_GO_ID}");
    }

    [Test]
    public async Task ActiveAccountsAreThoseOfTheEnvironmentEachStoreUses()
    {
        await SaveSettingsAsync(NewSettings(productionGoId: PRODUCTION_GO_ID));
        await SaveSettingsAsync(NewSettings(testGoId: OTHER_GO_ID, productionGoId: PRODUCTION_GO_ID, useProduction: true), SECOND_STORE_ID);

        var accounts = await _settingsProvider.GetAllCredentialsAsync(true);

        accounts.Select(credentials => credentials.AccountKey).Should().BeEquivalentTo($"test:{GO_ID}", $"production:{PRODUCTION_GO_ID}");
    }

    [Test]
    public async Task EnvironmentThatIsNotConfiguredGivesNoAccount()
    {
        await SaveSettingsAsync(NewSettings(useProduction: true));

        (await _settingsProvider.GetAllCredentialsAsync(true)).Should().BeEmpty("production is active and not configured");
        (await _settingsProvider.GetAllCredentialsAsync()).Should().ContainSingle().Which.AccountKey.Should().Be($"test:{GO_ID}");
    }

    #endregion
}
