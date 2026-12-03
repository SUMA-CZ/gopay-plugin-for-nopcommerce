using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using Moq;
using Nop.Plugin.Payments.GoPay.Components;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Models.Checkout;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checkout;

/// <summary>
/// The payment method logos under the payment option on the payment method step (CHK-11): the ones the merchant chose,
/// in both checkout modes, only when the option is in the list
/// </summary>
[TestFixture]
public class PaymentMethodLogosTests : GoPayTest
{
    private const string VIEW = "~/Plugins/Payments.GoPay/Views/Public/_PaymentMethodLogos.cshtml";

    [SetUp]
    public void SetUpLogos()
    {
        var httpContextAccessor = new Mock<IHttpContextAccessor>();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(new DefaultHttpContext());
        Context.Use(httpContextAccessor.Object);
    }

    private static CheckoutPaymentMethodModel NewModel(params string[] systemNames)
    {
        var model = new CheckoutPaymentMethodModel();
        foreach (var systemName in systemNames)
            model.PaymentMethods.Add(new CheckoutPaymentMethodModel.PaymentMethodModel { PaymentMethodSystemName = systemName });

        return model;
    }

    /// <summary>
    /// Render the component the way the payment method step does and get the codes of the logos it shows; null when it shows nothing
    /// </summary>
    private async Task<IList<string>> InvokeAsync(string widgetZone, object additionalData)
    {
        var result = await Context.Create<PaymentMethodLogosViewComponent>().InvokeAsync(widgetZone, additionalData);
        if (result is ContentViewComponentResult content)
        {
            content.Content.Should().BeEmpty();
            return null;
        }

        var view = result.Should().BeOfType<ViewViewComponentResult>().Subject;
        view.ViewName.Should().Be(VIEW);

        return view.ViewData.Model.Should().BeAssignableTo<IList<string>>().Subject;
    }

    [TestCase(nameof(PublicWidgetZones.CheckoutPaymentMethodBottom))]
    [TestCase(nameof(PublicWidgetZones.OpCheckoutPaymentMethodBottom))]
    public async Task ShowsTheChosenLogosInTheirOrderInBothCheckoutModes(string zone)
    {
        var widgetZone = (string)typeof(PublicWidgetZones).GetProperty(zone)!.GetValue(null);
        await SaveSettingsAsync(new GoPaySettings { PaymentMethodLogos = [GoPayPaymentMethodLogo.GOOGLE_PAY, "unknown", GoPayPaymentMethodLogo.VISA] });

        (await InvokeAsync(widgetZone, NewModel("Payments.CheckMoneyOrder", GoPayDefaults.SystemName)))
            .Should().Equal(GoPayPaymentMethodLogo.VISA, GoPayPaymentMethodLogo.GOOGLE_PAY);
    }

    [Test]
    public async Task CardBrandsAreShownUntilTheMerchantChooses()
    {
        new GoPaySettings().PaymentMethodLogos.Should().Equal(GoPayPaymentMethodLogo.VISA, GoPayPaymentMethodLogo.MASTERCARD);

        (await InvokeAsync(PublicWidgetZones.CheckoutPaymentMethodBottom, NewModel(GoPayDefaults.SystemName)))
            .Should().Equal(GoPayPaymentMethodLogo.VISA, GoPayPaymentMethodLogo.MASTERCARD);
    }

    [Test]
    public async Task ShowsNothingWithoutLogosOrWithoutThePaymentOption()
    {
        await SaveSettingsAsync(new GoPaySettings { PaymentMethodLogos = [GoPayPaymentMethodLogo.VISA] });
        (await InvokeAsync(PublicWidgetZones.CheckoutPaymentMethodBottom, NewModel("Payments.CheckMoneyOrder"))).Should().BeNull();
        (await InvokeAsync(PublicWidgetZones.CheckoutPaymentMethodBottom, null)).Should().BeNull();
        (await InvokeAsync(PublicWidgetZones.CheckoutPaymentMethodTop, NewModel(GoPayDefaults.SystemName))).Should().BeNull();

        await SaveSettingsAsync(new GoPaySettings { PaymentMethodLogos = [] });
        (await InvokeAsync(PublicWidgetZones.CheckoutPaymentMethodBottom, NewModel(GoPayDefaults.SystemName))).Should().BeNull();
    }

    [Test]
    public async Task PluginRendersTheLogosBelowTheListOfOptions()
    {
        var paymentMethod = Context.Create<GoPayPaymentMethod>();
        var zones = await paymentMethod.GetWidgetZonesAsync();

        foreach (var zone in new[] { PublicWidgetZones.CheckoutPaymentMethodBottom, PublicWidgetZones.OpCheckoutPaymentMethodBottom })
        {
            zones.Should().Contain(zone);
            paymentMethod.GetWidgetViewComponent(zone).Should().Be(typeof(PaymentMethodLogosViewComponent));
        }
    }

    [Test]
    public void EveryLogoIsShippedAndItsSourceAndLicenseAreRecorded()
    {
        var notice = File.ReadAllText(Path.Combine(PluginSource.Directory, "Content", "payment-logos", "NOTICE.txt"));
        notice.Should().Contain("MIT").And.Contain("Copyright 2015 Shopify Inc");

        var files = Directory.GetFiles(Path.Combine(PluginSource.Directory, "Content", "payment-logos"), "*.svg").Select(Path.GetFileName).ToList();
        files.Should().BeEquivalentTo(GoPayPaymentMethodLogo.All.Select(code => Path.GetFileName(GoPayPaymentMethodLogo.GetPath(code))));
        foreach (var file in files)
        {
            notice.Should().Contain($"  {file} ", "the notice names the source of every file");
            File.ReadAllText(Path.Combine(PluginSource.Directory, "Content", "payment-logos", file)).Should().NotContain("<script").And.NotContain("href");
        }
    }
}
