using AwesomeAssertions;
using Nop.Core.Domain.Directory;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Catalog;
using Nop.Services.Localization;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checkout;

/// <summary>
/// Which currency is charged and how much (CUR-1 to CUR-3, PAY-1). The shop of the tests sells in USD, which is also
/// the currency its exchange rates are kept against; EUR (0.86) and GBP (0.75) exist and are not published
/// </summary>
[TestFixture]
public class CurrencyServiceTests : CheckoutTest
{
    private static GoPaySettings NewSettings(string[] accepted, string fallback = null)
    {
        return new GoPaySettings
        {
            AcceptedCurrencyCodes = accepted.ToList(),
            UnacceptedCurrencyBehavior = fallback is null ? UnacceptedCurrencyBehavior.DoNotOffer : UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = fallback
        };
    }

    private async Task<string> GetChargeCurrencyCodeAsync(GoPaySettings settings, string customerCurrencyCode)
    {
        return await Get<GoPayCurrencyService>().GetChargeCurrencyCodeAsync(settings, customerCurrencyCode);
    }

    /// <summary>
    /// The text nopCommerce shows for an amount, with its own rounding
    /// </summary>
    private static async Task<string> FormatAsync(decimal amount, string currencyCode)
    {
        var language = (await GetService<ILanguageService>().GetAllLanguagesAsync()).First();

        return await GetService<IPriceFormatter>().FormatPriceAsync(amount, true, currencyCode, false, language.Id);
    }

    #region Currency

    [Test]
    public async Task AcceptedCurrencyOfTheCustomerIsCharged()
    {
        (await GetChargeCurrencyCodeAsync(NewSettings(["EUR", "USD"]), "USD")).Should().Be("USD");
        (await GetChargeCurrencyCodeAsync(NewSettings(["EUR", "USD"], fallback: "EUR"), "USD")).Should().Be("USD");
        (await GetChargeCurrencyCodeAsync(NewSettings(["eur"]), " Eur ")).Should().Be("EUR", "codes are compared without regard to case");
    }

    [Test]
    public async Task NothingIsChargedWhenNoCurrencyIsAccepted()
    {
        (await GetChargeCurrencyCodeAsync(new GoPaySettings(), "USD")).Should().BeNull();
        (await GetChargeCurrencyCodeAsync(new GoPaySettings { AcceptedCurrencyCodes = null }, "USD")).Should().BeNull();
        (await GetChargeCurrencyCodeAsync(NewSettings([], fallback: "EUR"), "USD")).Should().BeNull("the fallback currency has to be accepted too");
    }

    [Test]
    public async Task NothingIsChargedInACurrencyGoPayDoesNotHave()
    {
        //JPY exists in the shop, but is not one of GoPay's seven
        (await GetChargeCurrencyCodeAsync(NewSettings(["JPY", "EUR"]), "JPY")).Should().BeNull();
        (await GetChargeCurrencyCodeAsync(NewSettings(["JPY"], fallback: "JPY"), "USD")).Should().BeNull();
    }

    [Test]
    public async Task UnacceptedCurrencyIsNotChargedWhenTheSettingSaysDoNotOffer()
    {
        var settings = NewSettings(["EUR"]);
        settings.FallbackCurrencyCode = "EUR";

        (await GetChargeCurrencyCodeAsync(settings, "USD")).Should().BeNull();
        (await GetChargeCurrencyCodeAsync(settings, null)).Should().BeNull();
    }

    [Test]
    public async Task UnacceptedCurrencyIsChargedInTheFallbackCurrency()
    {
        //EUR is not published: the customer cannot shop in it, but can be charged in it
        (await GetChargeCurrencyCodeAsync(NewSettings(["EUR"], fallback: "EUR"), "USD")).Should().Be("EUR");
        (await GetChargeCurrencyCodeAsync(NewSettings(["EUR", "GBP"], fallback: "gbp"), "USD")).Should().Be("GBP");
    }

    [Test]
    public async Task FallbackCurrencyIsNotChargedWhenItIsNotAccepted()
    {
        (await GetChargeCurrencyCodeAsync(NewSettings(["GBP"], fallback: "EUR"), "USD")).Should().BeNull();
        (await GetChargeCurrencyCodeAsync(NewSettings(["GBP"], fallback: ""), "USD")).Should().BeNull();
    }

    [Test]
    public async Task FallbackCurrencyIsNotChargedWhenTheShopDoesNotHaveIt()
    {
        (await GetChargeCurrencyCodeAsync(NewSettings(["CZK"], fallback: "CZK"), "USD")).Should().BeNull();

        await SetCurrencyAsync("CZK", rate: 21.5M);
        (await GetChargeCurrencyCodeAsync(NewSettings(["CZK"], fallback: "CZK"), "USD")).Should().Be("CZK");
    }

    [Test]
    public async Task FallbackCurrencyIsNotChargedWhenItHasNoRate()
    {
        await SetCurrencyAsync("EUR", rate: 0M);

        (await GetChargeCurrencyCodeAsync(NewSettings(["EUR"], fallback: "EUR"), "USD")).Should().BeNull();
        (await Get<GoPayCurrencyService>().GetOrderChargeAsync(await CreateOrderAsync(100M), NewSettings(["EUR"], fallback: "EUR"))).Should().BeNull();
    }

    #endregion

    #region Amount of an order

    [Test]
    public async Task AcceptedCurrencyIsChargedWithTheRateStoredOnTheOrder()
    {
        //the rate of the shop changed after the order was placed; the order keeps its own
        await SetCurrencyAsync("EUR", rate: 0.9M);
        var order = await ReloadOrderAsync((await CreateOrderAsync(123.45M, "EUR", 0.86M)).Id);

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, NewSettings(["EUR"]));

        charge.CurrencyCode.Should().Be("EUR");
        charge.Amount.Should().Be(106.17M, "123.45 x 0.86 = 106.167");
        charge.AmountInMinorUnits.Should().Be(10617);
        charge.Rate.Should().Be(0.86M);
        charge.IsFallbackCurrency.Should().BeFalse();
    }

    [Test]
    public async Task OrderInThePrimaryStoreCurrencyIsChargedItsTotal()
    {
        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(await CreateOrderAsync(1234.5M), NewSettings(["USD"], fallback: "USD"));

        charge.CurrencyCode.Should().Be("USD");
        charge.Amount.Should().Be(1234.5M);
        charge.AmountInMinorUnits.Should().Be(123450);
        charge.Rate.Should().Be(1M);
        charge.IsFallbackCurrency.Should().BeFalse();
    }

    [Test]
    public async Task FallbackCurrencyIsChargedWithTheRateOfTheShopAtThatMoment()
    {
        //the customer shopped in GBP, which is not accepted; the rate on the order is the GBP one and is not used
        var order = await CreateOrderAsync(123.45M, "GBP", 0.75M);
        var settings = NewSettings(["EUR"], fallback: "EUR");

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, settings);

        charge.CurrencyCode.Should().Be("EUR");
        charge.Amount.Should().Be(106.17M, "123.45 x 0.86 = 106.167");
        charge.AmountInMinorUnits.Should().Be(10617);
        charge.Rate.Should().Be(0.86M);
        charge.IsFallbackCurrency.Should().BeTrue();

        //paying again after the rate changed: the rate of that day
        await SetCurrencyAsync("EUR", rate: 0.91M);
        charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, settings);

        charge.Amount.Should().Be(112.34M, "123.45 x 0.91 = 112.3395");
        charge.AmountInMinorUnits.Should().Be(11234);
        charge.Rate.Should().Be(0.91M);
    }

    [Test]
    public async Task FallbackRateIsTheOneBetweenThePrimaryStoreCurrencyAndTheFallbackCurrency()
    {
        //the shop sells in EUR, its rates are kept against USD: 1 EUR = 0.75 / 0.86 GBP
        await SetPrimaryStoreCurrencyAsync("EUR");
        var order = await CreateOrderAsync(1000M, "EUR", 1M);

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, NewSettings(["GBP"], fallback: "GBP"));

        charge.CurrencyCode.Should().Be("GBP");
        charge.Rate.Should().Be(0.87209302M, "0.75 / 0.86 = 0.872093023..., kept with eight decimals as in the payment table");
        charge.Amount.Should().Be(872.09M);
        charge.Amount.Should().Be(Math.Round(order.OrderTotal * charge.Rate, 2), "the amount can be computed again from the order total and the rate of the charge");
        charge.IsFallbackCurrency.Should().BeTrue();
    }

    [Test]
    public async Task NothingIsChargedForAnOrderWithoutACurrencyToCharge()
    {
        var order = await CreateOrderAsync(100M, "GBP", 0.75M);

        (await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, NewSettings(["EUR"]))).Should().BeNull();
        (await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, new GoPaySettings())).Should().BeNull();
    }

    [Test]
    public async Task RateOfAChargeHasEightDecimals()
    {
        //an order that was not read from the database yet carries the rate with all its digits
        var order = await CreateOrderAsync(10000M, "EUR", 0.123456789012M);

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, NewSettings(["EUR"]));

        charge.Rate.Should().Be(0.12345679M);
        charge.Amount.Should().Be(1234.57M, "10000 x 0.12345679 = 1234.5679");
    }

    #endregion

    #region Rounding

    [TestCase("100", "1", "USD", "100.00", 10000)]
    [TestCase("123.455", "25.5", "CZK", "3148.10", 314810)]
    [TestCase("100", "0.86", "EUR", "86.00", 8600)]
    [TestCase("19.99", "0.04651163", "USD", "0.93", 93)]
    public async Task AmountOfATotalAtARateIsWhatAnOrderWithThatRateIsCharged(string total, string rate, string currencyCode, string expectedAmount, long expectedMinorUnits)
    {
        //the one calculation behind a new payment and behind the check whether an earlier payment still matches its order
        var orderTotal = decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture);
        var currencyRate = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);
        var order = await CreateOrderAsync(orderTotal, currencyCode, currencyRate);
        var currencyService = Get<GoPayCurrencyService>();

        var (amount, amountInMinorUnits) = await currencyService.GetAmountAsync(orderTotal, currencyRate, currencyCode);

        amount.Should().Be(decimal.Parse(expectedAmount, System.Globalization.CultureInfo.InvariantCulture));
        amountInMinorUnits.Should().Be(expectedMinorUnits);
        var charge = await currencyService.GetOrderChargeAsync(order, NewSettings([currencyCode]));
        (charge.Amount, charge.AmountInMinorUnits).Should().Be((amount, amountInMinorUnits));
    }

    //nopCommerce rounds a price with Math.Round(value, 2): a half goes to the even neighbour
    [TestCase("10.125", "10.12", 1012)]
    [TestCase("10.135", "10.14", 1014)]
    [TestCase("10.1251", "10.13", 1013)]
    [TestCase("10.1249", "10.12", 1012)]
    [TestCase("0.005", "0.00", 0)]
    [TestCase("0.015", "0.02", 2)]
    [TestCase("99.995", "100.00", 10000)]
    public async Task AmountIsRoundedAsNopCommerceRoundsAPrice(string total, string expectedAmount, long expectedMinorUnits)
    {
        var order = await CreateOrderAsync(decimal.Parse(total, System.Globalization.CultureInfo.InvariantCulture));

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, NewSettings(["USD"]));

        charge.Amount.Should().Be(decimal.Parse(expectedAmount, System.Globalization.CultureInfo.InvariantCulture));
        charge.AmountInMinorUnits.Should().Be(expectedMinorUnits);
        (await FormatAsync(charge.Amount, "USD")).Should().Be(await FormatAsync(order.OrderTotal, "USD"), "it is the amount nopCommerce shows for the order total");
    }

    [TestCase(RoundingType.Rounding001, "2512.26", 251226)]
    [TestCase(RoundingType.Rounding005Up, "2512.30", 251230)]
    [TestCase(RoundingType.Rounding005Down, "2512.25", 251225)]
    [TestCase(RoundingType.Rounding01Up, "2512.30", 251230)]
    [TestCase(RoundingType.Rounding01Down, "2512.30", 251230)]
    [TestCase(RoundingType.Rounding05, "2512.50", 251250)]
    [TestCase(RoundingType.Rounding1, "2512.00", 251200)]
    [TestCase(RoundingType.Rounding1Up, "2513.00", 251300)]
    public async Task AmountFollowsTheCashRoundingOfTheChargedCurrency(RoundingType roundingType, string expectedAmount, long expectedMinorUnits)
    {
        await SetCurrencyAsync("CZK", rate: 20M, roundingType: roundingType);
        //125.61315 x 20 = 2512.263
        var order = await CreateOrderAsync(125.61315M, "CZK", 20M);
        var priceCalculationService = GetService<IPriceCalculationService>();

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, NewSettings(["CZK"]));
        var fallbackCharge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(await CreateOrderAsync(125.61315M), NewSettings(["CZK"], fallback: "CZK"));

        charge.Amount.Should().Be(priceCalculationService.Round(2512.263M, roundingType));
        charge.Amount.Should().Be(decimal.Parse(expectedAmount, System.Globalization.CultureInfo.InvariantCulture));
        charge.AmountInMinorUnits.Should().Be(expectedMinorUnits);
        fallbackCharge.Amount.Should().Be(charge.Amount);
        fallbackCharge.AmountInMinorUnits.Should().Be(expectedMinorUnits);
    }

    [Test]
    public async Task AmountOfACurrencyTheShopNoLongerHasIsRoundedToTwoDecimals()
    {
        //the customer ordered in PLN and the merchant deleted the currency afterwards; nopCommerce shows such an order the same way
        var order = await CreateOrderAsync(100M, "PLN", 4.23456M);

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, NewSettings(["PLN"]));

        charge.CurrencyCode.Should().Be("PLN");
        charge.Amount.Should().Be(423.46M);
        charge.AmountInMinorUnits.Should().Be(42346);
    }

    #endregion

    #region Minor units

    [Test]
    public void EveryGoPayCurrencyHasAHundredMinorUnits()
    {
        var currencyService = Get<GoPayCurrencyService>();

        GoPayDefaults.SupportedCurrencies.Should().BeEquivalentTo("CZK", "EUR", "PLN", "USD", "GBP", "HUF", "RON");
        foreach (var currencyCode in GoPayDefaults.SupportedCurrencies)
            currencyService.ToMinorUnits(1234.56M, currencyCode).Should().Be(123456, currencyCode);

        currencyService.ToMinorUnits(1500M, "huf").Should().Be(150000);
        currencyService.ToMinorUnits(0M, "CZK").Should().Be(0);
        currencyService.ToMinorUnits(0.01M, "EUR").Should().Be(1);
        currencyService.ToMinorUnits(10.125M, "EUR").Should().Be(1012, "rounded as nopCommerce rounds a price");
        currencyService.ToMinorUnits(10.135M, "EUR").Should().Be(1014);
        currencyService.ToMinorUnits(-12.34M, "EUR").Should().Be(-1234);
    }

    [Test]
    public void AmountOfACurrencyGoPayDoesNotHaveIsNotConverted()
    {
        var currencyService = Get<GoPayCurrencyService>();

        FluentActions.Invoking(() => currencyService.ToMinorUnits(100M, "JPY")).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => currencyService.ToMinorUnits(100M, null)).Should().Throw<ArgumentException>();
    }

    #endregion
}
