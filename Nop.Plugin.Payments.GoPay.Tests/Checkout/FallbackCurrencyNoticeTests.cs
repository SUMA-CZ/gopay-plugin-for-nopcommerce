using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Nop.Plugin.Payments.GoPay.Components;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Models.ShoppingCart;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checkout;

/// <summary>
/// The notice on the confirm step of checkout (CUR-3): the customer is told the currency and the amount
/// before confirming, when this payment option is selected and the fallback currency is charged
/// </summary>
[TestFixture]
public class FallbackCurrencyNoticeTests : CheckoutTest
{
    private const string VIEW = "~/Plugins/Payments.GoPay/Views/Public/_FallbackCurrencyNotice.cshtml";

    /// <summary>
    /// EUR is the only accepted currency and the fallback one; the customer shops in USD
    /// </summary>
    private async Task ConfigureFallbackAsync(UnacceptedCurrencyBehavior behavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency)
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = behavior;
            settings.FallbackCurrencyCode = "EUR";
        });
    }

    /// <summary>
    /// Render the component the way the confirm step does and get the text it shows; null when it shows nothing
    /// </summary>
    private async Task<string> InvokeAsync(string widgetZone = null, object additionalData = null)
    {
        var result = await Context.Create<FallbackCurrencyNoticeViewComponent>()
            .InvokeAsync(widgetZone ?? PublicWidgetZones.OrderSummaryPaymentMethodInfo, additionalData ?? new ShoppingCartModel.OrderReviewDataModel { Display = true });

        if (result is ContentViewComponentResult content)
        {
            content.Content.Should().BeEmpty();
            return null;
        }

        var view = result.Should().BeOfType<ViewViewComponentResult>().Subject;
        view.ViewName.Should().Be(VIEW);

        return view.ViewData.Model.Should().BeOfType<string>().Subject;
    }

    [Test]
    public async Task TellsTheCurrencyAndTheAmountWhenTheOptionIsSelectedAndTheFallbackCurrencyIsCharged()
    {
        await ConfigureFallbackAsync();
        await CreateCartAsync(1234.56M);
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);

        //1234.56 x 0.86 = 1061.7216
        (await InvokeAsync()).Should().Be(GetText("Plugins.Payments.GoPay.Checkout.FallbackCurrency", "EUR", "€1061.72"));
    }

    [Test]
    public async Task AmountIsTheOneAnOrderPlacedNowIsChargedIncludingTheFee()
    {
        await InstallTextsAsync();
        var settings = await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
            settings.AdditionalFee = 10M;
        });
        await ActivatePaymentMethodAsync();
        await CreateCartAsync(1234.56M);
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);

        var notice = await InvokeAsync();

        //(1234.56 + 10) x 0.86 = 1070.3216
        notice.Should().Be(GetText("Plugins.Payments.GoPay.Checkout.FallbackCurrency", "EUR", "€1070.32"));
        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(await CreateOrderAsync(1244.56M), settings);
        charge.Amount.Should().Be(1070.32M);
        charge.AmountInMinorUnits.Should().Be(107032);
    }

    [Test]
    public async Task ShowsNothingWhenAnotherPaymentOptionIsSelected()
    {
        await ConfigureFallbackAsync();
        await CreateCartAsync(1234.56M);

        (await InvokeAsync()).Should().BeNull("no payment option is selected");

        await SelectPaymentMethodAsync("Payments.CheckMoneyOrder");
        (await InvokeAsync()).Should().BeNull();
    }

    [Test]
    public async Task ShowsNothingWhenTheCustomerIsChargedInTheirOwnCurrency()
    {
        await ConfigureFallbackAsync();
        await CreateCartAsync(1234.56M);
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);
        await UseCustomerCurrencyAsync("EUR");

        (await InvokeAsync()).Should().BeNull();
    }

    [Test]
    public async Task ShowsNothingWhenTheFallbackCurrencyIsNotUsed()
    {
        await ConfigureFallbackAsync(UnacceptedCurrencyBehavior.DoNotOffer);
        await CreateCartAsync(1234.56M);
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);

        (await InvokeAsync()).Should().BeNull();
    }

    [Test]
    public async Task ShowsNothingOutsideTheConfirmStep()
    {
        await ConfigureFallbackAsync();
        await CreateCartAsync(1234.56M);
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);

        (await InvokeAsync(PublicWidgetZones.OrderSummaryTotals)).Should().BeNull();
        (await InvokeAsync(additionalData: new ShoppingCartModel.OrderReviewDataModel { Display = false })).Should().BeNull();
    }

    [Test]
    public async Task ShowsNothingWhenNothingIsConfigured()
    {
        await SelectPaymentMethodAsync(GoPayDefaults.SystemName);

        (await InvokeAsync()).Should().BeNull();
    }
}
