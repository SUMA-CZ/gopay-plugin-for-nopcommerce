using AwesomeAssertions;
using Nop.Core.Domain.Directory;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Catalog;
using Nop.Services.Directory;
using Nop.Services.Orders;
using Nop.Web.Factories;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checkout;

/// <summary>
/// CUR-2: a customer shopping in an accepted currency is charged the amount checkout showed. The total nopCommerce shows
/// in checkout for a cart is compared with what the plugin charges for the order nopCommerce places for that cart.
/// Checkout converts the total with the rates of the two currencies; the order keeps one rate, their quotient,
/// in a column with four decimals. The tests show where the two agree and where they do not.
/// The database of the tests (SQLite) keeps more digits of the rate than the databases of a shop do,
/// so the stored rate is made here by rounding to four decimals
/// </summary>
[TestFixture]
public class CheckoutTotalComparisonTests : CheckoutTest
{
    /// <summary>
    /// Get the total checkout shows for a cart with one product, and what is charged for the order placed for it
    /// </summary>
    /// <param name="price">Price of the product in the primary store currency</param>
    /// <param name="customerCurrencyCode">Currency the customer shops in; it is accepted</param>
    /// <param name="rateAsStored">Whether the rate of the order has the four decimals of its database column;
    /// otherwise all the digits it has in memory right after the order is placed</param>
    private async Task<(string Shown, string Charged, GoPayCharge Charge)> CompareAsync(decimal price, string customerCurrencyCode, bool rateAsStored)
    {
        var customerCurrency = await UseCustomerCurrencyAsync(customerCurrencyCode);
        var cart = await CreateCartAsync(price);

        //the order total of the confirm step (OrderTotalsViewComponent)
        var shown = (await GetService<IShoppingCartModelFactory>().PrepareOrderTotalsModelAsync(cart, false)).OrderTotal;

        //what nopCommerce stores when the order is placed (OrderProcessingService.PrepareAndValidateCustomerAsync, SaveOrderDetailsAsync)
        var total = (await GetService<IOrderTotalCalculationService>().GetShoppingCartTotalAsync(cart)).shoppingCartTotal.Value;
        var primaryStoreCurrency = await GetService<ICurrencyService>().GetCurrencyByIdAsync(GetService<CurrencySettings>().PrimaryStoreCurrencyId);
        var rate = customerCurrency.Rate / primaryStoreCurrency.Rate;
        var order = await CreateOrderAsync(total, customerCurrencyCode, rateAsStored ? Math.Round(rate, 4) : rate);

        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, new GoPaySettings { AcceptedCurrencyCodes = [customerCurrencyCode] });
        charge.CurrencyCode.Should().Be(customerCurrencyCode);
        charge.IsFallbackCurrency.Should().BeFalse();

        //the charged amount written the way checkout writes the total
        var charged = await GetService<IPriceFormatter>().FormatPriceAsync(charge.Amount, true, false);

        return (shown, charged, charge);
    }

    [TestCase("1234.56", "$1,234.56", 123456)]
    [TestCase("0.01", "$0.01", 1)]
    [TestCase("19.99", "$19.99", 1999)]
    [TestCase("99999.99", "$99,999.99", 9999999)]
    public async Task PrimaryStoreCurrencyIsChargedExactlyAsShown(string price, string expected, long expectedMinorUnits)
    {
        var (shown, charged, charge) = await CompareAsync(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), "USD", rateAsStored: true);

        shown.Should().Be(expected);
        charged.Should().Be(shown);
        charge.AmountInMinorUnits.Should().Be(expectedMinorUnits);
    }

    //the shop of the tests is set up as nopCommerce installs it: it sells in the currency its exchange rates are kept against,
    //so the rate of an order is the rate of the customer's currency, which has four decimals itself (EUR 0.86)
    [TestCase("1234.56", "€1061.72", 106172)]
    [TestCase("0.01", "€0.01", 1)]
    [TestCase("19.99", "€17.19", 1719)]
    [TestCase("99999.99", "€85999.99", 8599999)]
    [TestCase("12.5", "€10.75", 1075)]
    public async Task OtherCurrencyIsChargedExactlyAsShownWhenTheShopSellsInTheCurrencyOfItsExchangeRates(string price, string expected, long expectedMinorUnits)
    {
        var (shown, charged, charge) = await CompareAsync(decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), "EUR", rateAsStored: true);

        shown.Should().Be(expected);
        charged.Should().Be(shown);
        charge.AmountInMinorUnits.Should().Be(expectedMinorUnits);
    }

    [Test]
    public async Task RateWithMoreThanFourDecimalsGivesTheShownTotalWhileTheOrderHasAllItsDigits()
    {
        //the shop sells in CZK, its rates are kept against USD (1 USD = 21.5 CZK); the customer shops in USD.
        //Checkout: 10000 / 21.5 = 465.116...; the rate of the order: 1 / 21.5 = 0.0465116279...
        await SetCurrencyAsync("CZK", rate: 21.5M);
        await SetPrimaryStoreCurrencyAsync("CZK");

        var (shown, charged, charge) = await CompareAsync(10000M, "USD", rateAsStored: false);

        shown.Should().Be("$465.12");
        charged.Should().Be(shown);
        charge.Rate.Should().Be(0.04651163M);
    }

    [Test]
    public async Task RateWithMoreThanFourDecimalsGivesAnotherAmountOnceTheOrderIsReadFromTheDatabase()
    {
        //the same shop and cart; the column Order.CurrencyRate keeps 0.0465, and 10000 x 0.0465 = 465.00.
        //It is also the total nopCommerce shows on the order page from then on (OrderModelFactory)
        await SetCurrencyAsync("CZK", rate: 21.5M);
        await SetPrimaryStoreCurrencyAsync("CZK");

        var (shown, charged, charge) = await CompareAsync(10000M, "USD", rateAsStored: true);

        shown.Should().Be("$465.12");
        charged.Should().Be("$465.00", "known difference: the order's own rate has four decimals");
        charge.Rate.Should().Be(0.0465M);
        charge.AmountInMinorUnits.Should().Be(46500);
    }
}
