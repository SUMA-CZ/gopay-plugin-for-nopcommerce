using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Moq;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Web.Framework.Events;
using Nop.Web.Framework.Models;
using Nop.Web.Models.Checkout;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checkout;

/// <summary>
/// The logo next to the payment option in checkout is the merchant's choice (CHK-3): the neutral one, GoPay's, or none.
/// Both checkout modes show the same model, so one rewrite of the model serves both
/// </summary>
[TestFixture]
public class LogoTests : GoPayTest
{
    private const string ICON_URL = "/Plugins/Payments.GoPay/logo.png";
    private const string NEUTRAL_URL = "/Plugins/Payments.GoPay/Content/neutral-logo.png";
    private const string GOPAY_URL = "/Plugins/Payments.GoPay/Content/gopay-logo.svg";
    private const string OTHER_URL = "/Plugins/Payments.CheckMoneyOrder/logo.jpg";

    [SetUp]
    public void SetUpLogo()
    {
        var httpContextAccessor = new Mock<IHttpContextAccessor>();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(new DefaultHttpContext());
        Context.Use(httpContextAccessor.Object);
    }

    private async Task<CheckoutPaymentMethodModel> PrepareAsync(GoPayLogo logo)
    {
        await SaveSettingsAsync(new GoPaySettings { Logo = logo });
        var model = new CheckoutPaymentMethodModel();
        model.PaymentMethods.Add(new CheckoutPaymentMethodModel.PaymentMethodModel { PaymentMethodSystemName = "Payments.CheckMoneyOrder", LogoUrl = OTHER_URL });
        model.PaymentMethods.Add(new CheckoutPaymentMethodModel.PaymentMethodModel { PaymentMethodSystemName = GoPayDefaults.SystemName, LogoUrl = ICON_URL });

        await Context.Create<EventConsumer>().HandleEventAsync(new ModelPreparedEvent<BaseNopModel>(model));

        return model;
    }

    [TestCase(GoPayLogo.Neutral, NEUTRAL_URL)]
    [TestCase(GoPayLogo.GoPay, GOPAY_URL)]
    [TestCase(GoPayLogo.None, null)]
    public async Task CheckoutShowsTheLogoTheMerchantChoseAndLeavesOtherMethodsAlone(GoPayLogo logo, string expectedUrl)
    {
        var model = await PrepareAsync(logo);

        model.PaymentMethods[1].LogoUrl.Should().Be(expectedUrl);
        model.PaymentMethods[0].LogoUrl.Should().Be(OTHER_URL);
    }

    [Test]
    public void NeutralLogoIsTheDefaultAndTheLogosAreShippedNextToThePluginIcon()
    {
        new GoPaySettings().Logo.Should().Be(GoPayLogo.Neutral);
        File.Exists(Path.Combine(PluginSource.Directory, GoPayDefaults.NeutralLogoPath)).Should().BeTrue();
        File.Exists(Path.Combine(PluginSource.Directory, GoPayDefaults.GoPayLogoPath)).Should().BeTrue();
        File.Exists(Path.Combine(PluginSource.Directory, "logo.png")).Should().BeTrue();
    }

    [Test]
    public async Task ModelWithoutThePaymentOptionIsLeftAsItIs()
    {
        await SaveSettingsAsync(new GoPaySettings { Logo = GoPayLogo.None });
        var model = new CheckoutPaymentMethodModel();
        model.PaymentMethods.Add(new CheckoutPaymentMethodModel.PaymentMethodModel { PaymentMethodSystemName = "Payments.CheckMoneyOrder", LogoUrl = OTHER_URL });

        await Context.Create<EventConsumer>().HandleEventAsync(new ModelPreparedEvent<BaseNopModel>(model));

        model.PaymentMethods.Should().ContainSingle().Which.LogoUrl.Should().Be(OTHER_URL);
    }
}
