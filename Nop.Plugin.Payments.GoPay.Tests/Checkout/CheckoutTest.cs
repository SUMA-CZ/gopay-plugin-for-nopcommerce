using AwesomeAssertions;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Directory;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checkout;

/// <summary>
/// Base class of the checkout tests: the plugin configured with accepted credentials, currencies of the shop changed for a test,
/// the currency the customer shops in, a cart of the customer. Everything changed in the shop is put back after each test
/// </summary>
public abstract class CheckoutTest : GoPayTest
{
    protected const string GO_ID = "8123456789";

    private readonly Dictionary<int, (decimal Rate, bool Published, int RoundingTypeId)> _changedCurrencies = new();
    private readonly List<Currency> _insertedCurrencies = new();
    private readonly List<Product> _insertedProducts = new();
    private int? _originalCustomerCurrencyId;
    private int? _originalPrimaryStoreCurrencyId;
    private bool _textsInstalled;

    /// <summary>
    /// Gets the account state service of the test; GoPay "accepted" the credentials only when a test says so
    /// </summary>
    protected Mock<GoPayAccountStateService> AccountState { get; private set; }

    [SetUp]
    public async Task CheckoutSetUpAsync()
    {
        //the account state service is the storage part of the plugin; here only its answer matters
        AccountState = Context.Mock<GoPayAccountStateService>();

        _originalCustomerCurrencyId = (await GetCustomerAsync()).CurrencyId;
    }

    [TearDown]
    public async Task CheckoutTearDownAsync()
    {
        var customer = await GetCustomerAsync();
        var store = await GetService<IStoreContext>().GetCurrentStoreAsync();

        //cart and selected payment method
        var shoppingCartService = GetService<IShoppingCartService>();
        foreach (var item in await shoppingCartService.GetShoppingCartAsync(customer, ShoppingCartType.ShoppingCart, store.Id))
            await shoppingCartService.DeleteShoppingCartItemAsync(item);
        await GetService<IGenericAttributeService>().SaveAttributeAsync<string>(customer, NopCustomerDefaults.SelectedPaymentMethodAttribute, null, store.Id);
        foreach (var product in _insertedProducts)
            await GetService<IProductService>().DeleteProductAsync(product);
        _insertedProducts.Clear();

        //currencies
        var currencyService = GetService<ICurrencyService>();
        if (_originalPrimaryStoreCurrencyId.HasValue)
        {
            var currencySettings = GetService<CurrencySettings>();
            currencySettings.PrimaryStoreCurrencyId = _originalPrimaryStoreCurrencyId.Value;
            await GetService<ISettingService>().SaveSettingAsync(currencySettings);
        }
        _originalPrimaryStoreCurrencyId = null;
        await GetService<IWorkContext>().SetWorkingCurrencyAsync(await currencyService.GetCurrencyByIdAsync(_originalCustomerCurrencyId ?? 0));
        foreach (var (currencyId, original) in _changedCurrencies)
        {
            var currency = await currencyService.GetCurrencyByIdAsync(currencyId);
            (currency.Rate, currency.Published, currency.RoundingTypeId) = original;
            await currencyService.UpdateCurrencyAsync(currency);
        }
        _changedCurrencies.Clear();
        foreach (var currency in _insertedCurrencies)
            await currencyService.DeleteCurrencyAsync(currency);
        _insertedCurrencies.Clear();

        //payment method
        var paymentSettings = GetService<PaymentSettings>();
        if (paymentSettings.ActivePaymentMethodSystemNames.Remove(GoPayDefaults.SystemName))
            await GetService<ISettingService>().SaveSettingAsync(paymentSettings);

        //texts
        if (_textsInstalled)
            await Get<GoPayLocaleService>().UninstallAsync();
        _textsInstalled = false;
    }

    /// <summary>
    /// Get the current customer of the tests
    /// </summary>
    protected static async Task<Customer> GetCustomerAsync()
    {
        return await GetService<IWorkContext>().GetCurrentCustomerAsync();
    }

    /// <summary>
    /// Save settings with the credentials of the test environment filled in and USD accepted, changed by the test,
    /// and let the account state say whether GoPay accepted the credentials
    /// </summary>
    protected async Task<GoPaySettings> ConfigureAsync(Action<GoPaySettings> change = null, bool credentialsAccepted = true)
    {
        var settings = new GoPaySettings
        {
            TestGoId = GO_ID,
            TestClientId = "client",
            TestClientSecret = "secret",
            AcceptedCurrencyCodes = ["USD"]
        };
        change?.Invoke(settings);
        await SaveSettingsAsync(settings);

        AccountState.Setup(service => service.AreCredentialsAcceptedAsync(settings.UseProduction, settings.UseProduction ? settings.ProductionGoId : settings.TestGoId))
            .ReturnsAsync(credentialsAccepted);

        return settings;
    }

    /// <summary>
    /// Change a currency of the shop for the running test; a currency the shop does not have is added
    /// </summary>
    protected async Task<Currency> SetCurrencyAsync(string currencyCode, decimal? rate = null, bool? published = null, RoundingType? roundingType = null)
    {
        var currencyService = GetService<ICurrencyService>();
        var currency = await currencyService.GetCurrencyByCodeAsync(currencyCode);
        if (currency is null)
        {
            currency = new Currency
            {
                Name = currencyCode,
                CurrencyCode = currencyCode,
                Rate = rate ?? 1M,
                DisplayLocale = string.Empty,
                CustomFormatting = string.Empty,
                Published = published ?? false,
                DisplayOrder = 100,
                CreatedOnUtc = DateTime.UtcNow,
                UpdatedOnUtc = DateTime.UtcNow,
                RoundingType = roundingType ?? RoundingType.Rounding001
            };
            await currencyService.InsertCurrencyAsync(currency);
            _insertedCurrencies.Add(currency);

            return currency;
        }

        if (!_insertedCurrencies.Any(inserted => inserted.Id == currency.Id))
            _changedCurrencies.TryAdd(currency.Id, (currency.Rate, currency.Published, currency.RoundingTypeId));

        currency.Rate = rate ?? currency.Rate;
        currency.Published = published ?? currency.Published;
        currency.RoundingType = roundingType ?? currency.RoundingType;
        await currencyService.UpdateCurrencyAsync(currency);

        return currency;
    }

    /// <summary>
    /// Make a currency the primary store currency: the one prices and order totals are kept in.
    /// The exchange rates stay kept against USD. Services hold the settings they were built with,
    /// so call it before the first service of the test is asked for
    /// </summary>
    protected async Task SetPrimaryStoreCurrencyAsync(string currencyCode)
    {
        var currency = await SetCurrencyAsync(currencyCode);
        var currencySettings = GetService<CurrencySettings>();
        _originalPrimaryStoreCurrencyId ??= currencySettings.PrimaryStoreCurrencyId;
        currencySettings.PrimaryStoreCurrencyId = currency.Id;
        await GetService<ISettingService>().SaveSettingAsync(currencySettings);
    }

    /// <summary>
    /// Let the customer shop in a currency (it is published for that)
    /// </summary>
    protected async Task<Currency> UseCustomerCurrencyAsync(string currencyCode)
    {
        var currency = await SetCurrencyAsync(currencyCode, published: true);
        var workContext = GetService<IWorkContext>();
        await workContext.SetWorkingCurrencyAsync(currency);
        (await workContext.GetWorkingCurrencyAsync()).CurrencyCode.Should().Be(currencyCode);

        return currency;
    }

    /// <summary>
    /// Put one product with the passed price (in the primary store currency) into the cart of the customer. Nothing is shipped
    /// </summary>
    protected async Task<IList<ShoppingCartItem>> CreateCartAsync(decimal price, int quantity = 1)
    {
        var product = new Product
        {
            Name = "Checkout test product",
            ProductType = ProductType.SimpleProduct,
            Price = price,
            Published = true,
            VisibleIndividually = true,
            OrderMinimumQuantity = 1,
            OrderMaximumQuantity = 10000,
            ManageInventoryMethod = ManageInventoryMethod.DontManageStock,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
        await GetService<IProductService>().InsertProductAsync(product);
        _insertedProducts.Add(product);

        var customer = await GetCustomerAsync();
        var store = await GetService<IStoreContext>().GetCurrentStoreAsync();
        var shoppingCartService = GetService<IShoppingCartService>();
        (await shoppingCartService.AddToCartAsync(customer, product, ShoppingCartType.ShoppingCart, store.Id, quantity: quantity)).Should().BeEmpty();

        return await shoppingCartService.GetShoppingCartAsync(customer, ShoppingCartType.ShoppingCart, store.Id);
    }

    /// <summary>
    /// Select a payment method for the customer, as the payment method step of checkout does
    /// </summary>
    protected static async Task SelectPaymentMethodAsync(string systemName)
    {
        var store = await GetService<IStoreContext>().GetCurrentStoreAsync();
        await GetService<IGenericAttributeService>().SaveAttributeAsync(await GetCustomerAsync(), NopCustomerDefaults.SelectedPaymentMethodAttribute, systemName, store.Id);
    }

    /// <summary>
    /// Activate the plugin as a payment method, as the merchant does in admin
    /// </summary>
    protected static async Task ActivatePaymentMethodAsync()
    {
        var paymentSettings = GetService<PaymentSettings>();
        paymentSettings.ActivePaymentMethodSystemNames.Add(GoPayDefaults.SystemName);
        await GetService<ISettingService>().SaveSettingAsync(paymentSettings);
    }

    /// <summary>
    /// Write the texts of the plugin to the shop, as the installation does
    /// </summary>
    protected async Task InstallTextsAsync()
    {
        await Get<GoPayLocaleService>().InstallAsync();
        _textsInstalled = true;
    }

    /// <summary>
    /// Get an English text of the plugin from its text files
    /// </summary>
    protected static string GetText(string resourceName, params object[] arguments)
    {
        return string.Format(GoPayLocaleService.LoadResources("en")[resourceName], arguments);
    }
}
