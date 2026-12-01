using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Catalog;
using Nop.Services.Orders;
using Nop.Services.Payments;
using Nop.Web.Factories;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checkout;

/// <summary>
/// The payment option in checkout: when it is offered (CHK-4, CHK-5, CUR-1 to CUR-3), its fee (CHK-10) and its description (CHK-1, CHK-2).
/// The customer of the tests shops in USD unless a test changes it
/// </summary>
[TestFixture]
public class CheckoutServiceTests : CheckoutTest
{
    private const string DESCRIPTION = "Plugins.Payments.GoPay.PaymentMethodDescription";
    private const string FALLBACK_CURRENCY = "Plugins.Payments.GoPay.Checkout.FallbackCurrency";

    private async Task<bool> IsHiddenAsync(IList<ShoppingCartItem> cart = null)
    {
        return await Get<GoPayCheckoutService>().HidePaymentMethodAsync(cart ?? new List<ShoppingCartItem>());
    }

    #region Offered or hidden

    [Test]
    public async Task IsOfferedWhenConfiguredAcceptedAndTheCurrencyIsAccepted()
    {
        await ConfigureAsync();

        (await IsHiddenAsync()).Should().BeFalse();
        (await IsHiddenAsync(await CreateCartAsync(1200M))).Should().BeFalse();
    }

    [Test]
    public async Task IsHiddenWhenNothingIsConfigured()
    {
        (await IsHiddenAsync()).Should().BeTrue();

        AccountState.Verify(service => service.AreCredentialsAcceptedAsync(It.IsAny<bool>(), It.IsAny<string>()), Times.Never);
    }

    [TestCase(nameof(GoPaySettings.TestGoId))]
    [TestCase(nameof(GoPaySettings.TestClientId))]
    [TestCase(nameof(GoPaySettings.TestClientSecret))]
    public async Task IsHiddenWhenACredentialOfTheActiveEnvironmentIsMissing(string missing)
    {
        //the credentials of the other environment are complete and accepted; they do not count
        await ConfigureAsync(settings =>
        {
            settings.ProductionGoId = "8999999999";
            settings.ProductionClientId = "client";
            settings.ProductionClientSecret = "secret";
            typeof(GoPaySettings).GetProperty(missing).SetValue(settings, " ");
        });
        AccountState.Setup(service => service.AreCredentialsAcceptedAsync(It.IsAny<bool>(), It.IsAny<string>())).ReturnsAsync(true);

        (await IsHiddenAsync()).Should().BeTrue();
    }

    [Test]
    public async Task IsHiddenWhenTheCredentialsWereNotAccepted()
    {
        await ConfigureAsync(credentialsAccepted: false);

        (await IsHiddenAsync()).Should().BeTrue();
        AccountState.Verify(service => service.AreCredentialsAcceptedAsync(false, GO_ID), Times.Once);
    }

    [Test]
    public async Task ActiveEnvironmentDecidesWhichCredentialsHaveToBeAccepted()
    {
        //test credentials accepted, production ones not
        await ConfigureAsync(settings =>
        {
            settings.UseProduction = true;
            settings.ProductionGoId = "8999999999";
            settings.ProductionClientId = "client";
            settings.ProductionClientSecret = "secret";
        }, credentialsAccepted: false);
        AccountState.Setup(service => service.AreCredentialsAcceptedAsync(false, GO_ID)).ReturnsAsync(true);

        (await IsHiddenAsync()).Should().BeTrue();

        AccountState.Setup(service => service.AreCredentialsAcceptedAsync(true, "8999999999")).ReturnsAsync(true);
        (await IsHiddenAsync()).Should().BeFalse();
    }

    [Test]
    public async Task IsHiddenWhenNoCurrencyIsAccepted()
    {
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = []);

        (await IsHiddenAsync()).Should().BeTrue();
    }

    [Test]
    public async Task IsHiddenForAnUnacceptedCurrencyWhenTheSettingSaysDoNotOffer()
    {
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.DoNotOffer;
            settings.FallbackCurrencyCode = "EUR";
        });

        (await IsHiddenAsync()).Should().BeTrue();

        //a customer shopping in the accepted currency sees it
        await UseCustomerCurrencyAsync("EUR");
        (await IsHiddenAsync()).Should().BeFalse();
    }

    [Test]
    public async Task IsOfferedForAnUnacceptedCurrencyWhenTheFallbackCurrencyIsCharged()
    {
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });

        (await IsHiddenAsync()).Should().BeFalse();
    }

    [Test]
    public async Task IsHiddenWhenTheFallbackCurrencyCannotBeCharged()
    {
        //not accepted
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["GBP"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });
        (await IsHiddenAsync()).Should().BeTrue();

        //not a currency of the shop
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["CZK"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "CZK";
        });
        (await IsHiddenAsync()).Should().BeTrue();

        //without an exchange rate
        await SetCurrencyAsync("CZK", rate: 0M);
        (await IsHiddenAsync()).Should().BeTrue();

        await SetCurrencyAsync("CZK", rate: 21.5M);
        (await IsHiddenAsync()).Should().BeFalse();
    }

    [Test]
    public async Task IsHiddenForACartWithARecurringProduct()
    {
        await ConfigureAsync();
        var product = new Product
        {
            Name = "Recurring checkout test product",
            Price = 10M,
            Published = true,
            IsRecurring = true,
            RecurringCycleLength = 1,
            RecurringTotalCycles = 12
        };
        await GetService<IProductService>().InsertProductAsync(product);
        try
        {
            var cart = new List<ShoppingCartItem> { new() { CustomerId = (await GetCustomerAsync()).Id, ProductId = product.Id, StoreId = 1, Quantity = 1 } };

            (await IsHiddenAsync(cart)).Should().BeTrue();
            Context.Create<GoPayPaymentMethod>().RecurringPaymentType.Should().Be(RecurringPaymentType.NotSupported);
        }
        finally
        {
            await GetService<IProductService>().DeleteProductAsync(product);
        }
    }

    [Test]
    public async Task IsHiddenAndDoesNotThrowWhenTheStateCannotBeRead()
    {
        await ConfigureAsync();
        AccountState.Setup(service => service.AreCredentialsAcceptedAsync(false, GO_ID)).ThrowsAsync(new InvalidOperationException("no such table"));

        (await IsHiddenAsync()).Should().BeTrue();
    }

    [Test]
    public async Task NopCommerceListsTheOptionInCheckoutOnlyWhileItIsOffered()
    {
        await InstallTextsAsync();
        await ActivatePaymentMethodAsync();
        var cart = await CreateCartAsync(1200M);

        //not configured
        (await GetService<ICheckoutModelFactory>().PreparePaymentMethodModelAsync(cart, 0)).PaymentMethods
            .Should().NotContain(method => method.PaymentMethodSystemName == GoPayDefaults.SystemName);

        await ConfigureAsync();
        var option = (await GetService<ICheckoutModelFactory>().PreparePaymentMethodModelAsync(cart, 0)).PaymentMethods
            .Should().ContainSingle(method => method.PaymentMethodSystemName == GoPayDefaults.SystemName).Subject;
        option.Name.Should().Be("Online payment");
        option.Description.Should().Be(GetText(DESCRIPTION));
        option.Fee.Should().BeNullOrEmpty("there is no fee by default");

        //the customer switches to a currency that is not accepted
        await UseCustomerCurrencyAsync("EUR");
        (await GetService<ICheckoutModelFactory>().PreparePaymentMethodModelAsync(cart, 0)).PaymentMethods
            .Should().NotContain(method => method.PaymentMethodSystemName == GoPayDefaults.SystemName);
    }

    #endregion

    #region Fee

    [Test]
    public async Task FeeIsZeroByDefault()
    {
        await ConfigureAsync();
        var cart = await CreateCartAsync(1200M);

        (await Get<GoPayCheckoutService>().GetAdditionalHandlingFeeAsync(cart)).Should().Be(0M);
    }

    [Test]
    public async Task FixedFeeIsTheAmountOfTheSetting()
    {
        await ConfigureAsync(settings => settings.AdditionalFee = 12.5M);
        var cart = await CreateCartAsync(1200M);

        (await Get<GoPayCheckoutService>().GetAdditionalHandlingFeeAsync(cart)).Should().Be(12.5M);
    }

    [Test]
    public async Task PercentageFeeIsTakenFromTheTotalOfTheCart()
    {
        await ConfigureAsync(settings =>
        {
            settings.AdditionalFee = 2.5M;
            settings.AdditionalFeePercentage = true;
        });
        var cart = await CreateCartAsync(1200M);

        (await Get<GoPayCheckoutService>().GetAdditionalHandlingFeeAsync(cart)).Should().Be(30M);
    }

    [Test]
    public async Task NopCommerceAddsTheFeeToTheTotalAndShowsItNextToTheOption()
    {
        await ConfigureAsync(settings =>
        {
            settings.AdditionalFee = 2.5M;
            settings.AdditionalFeePercentage = true;
        });
        await ActivatePaymentMethodAsync();
        var cart = await CreateCartAsync(1200M);

        var option = (await GetService<ICheckoutModelFactory>().PreparePaymentMethodModelAsync(cart, 0)).PaymentMethods
            .Should().ContainSingle(method => method.PaymentMethodSystemName == GoPayDefaults.SystemName).Subject;
        option.Fee.Should().Be("$30.00");

        //the fee becomes part of the order total, and so of the amount charged, once the option is selected
        (await GetService<IOrderTotalCalculationService>().GetShoppingCartTotalAsync(cart)).shoppingCartTotal.Should().Be(1200M);
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);
        (await GetService<IOrderTotalCalculationService>().GetShoppingCartTotalAsync(cart)).shoppingCartTotal.Should().Be(1230M);
        (await GetService<IShoppingCartModelFactory>().PrepareOrderTotalsModelAsync(cart, false)).PaymentMethodAdditionalFee.Should().Be("$30.00");
    }

    #endregion

    #region Description

    [Test]
    public async Task DescriptionDoesNotMentionGoPay()
    {
        await InstallTextsAsync();
        await ConfigureAsync();

        var description = await Get<GoPayCheckoutService>().GetPaymentMethodDescriptionAsync();

        description.Should().Be(GetText(DESCRIPTION));
        description.Should().NotContainEquivalentOf("gopay");
    }

    [Test]
    public async Task DescriptionStatesTheCurrencyAndTheAmountWhenTheFallbackCurrencyIsCharged()
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });
        await CreateCartAsync(1234.56M);

        var description = await Get<GoPayCheckoutService>().GetPaymentMethodDescriptionAsync();

        //1234.56 x 0.86 = 1061.7216
        description.Should().Be($"{GetText(DESCRIPTION)} {GetText(FALLBACK_CURRENCY, "EUR", "€1061.72")}");
        description.Should().NotContainEquivalentOf("gopay");
    }

    [Test]
    public async Task DescriptionStatesOnlyTheCurrencyWhenTheOptionHasAFee()
    {
        //seen in the test shop: the total of the cart has the fee of the selected method only, so the list of the options
        //promised an amount without the fee
        await InstallTextsAsync();
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
            settings.AdditionalFee = 5M;
        });
        await ActivatePaymentMethodAsync();
        await CreateCartAsync(65M);
        var service = Get<GoPayCheckoutService>();

        (await service.GetPaymentMethodDescriptionAsync()).Should().Be($"{GetText(DESCRIPTION)} {GetText($"{FALLBACK_CURRENCY}.AmountUnknown", "EUR")}");

        //once the option is selected the total has the fee: (65 + 5) x 0.86
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);
        (await service.GetFallbackCurrencyNoticeAsync()).Should().Be(GetText(FALLBACK_CURRENCY, "EUR", "€60.20"));
        (await service.GetPaymentMethodDescriptionAsync()).Should().Be($"{GetText(DESCRIPTION)} {GetText($"{FALLBACK_CURRENCY}.AmountUnknown", "EUR")}",
            "the description does not depend on what is selected");
    }

    [Test]
    public async Task DescriptionStatesOnlyTheCurrencyWhileTheCartHasNoTotal()
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });

        var description = await Get<GoPayCheckoutService>().GetPaymentMethodDescriptionAsync();

        description.Should().Be($"{GetText(DESCRIPTION)} {GetText($"{FALLBACK_CURRENCY}.AmountUnknown", "EUR")}");
    }

    [Test]
    public async Task DescriptionIsPlainWhenTheCustomerIsChargedInTheirOwnCurrency()
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR", "USD"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });
        await CreateCartAsync(1234.56M);

        (await Get<GoPayCheckoutService>().GetPaymentMethodDescriptionAsync()).Should().Be(GetText(DESCRIPTION));
    }

    #endregion
}
