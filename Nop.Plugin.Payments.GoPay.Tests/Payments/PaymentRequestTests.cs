using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json.Linq;
using Nop.Core;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Tests.Api;
using Nop.Services.Directory;
using Nop.Services.Localization;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Payments;

/// <summary>
/// What GoPay is asked for when a payment is created (PAY-1 to PAY-4, CUR-2, CUR-3): everything comes from the order
/// as stored in the shop and from the settings of its store
/// </summary>
[TestFixture]
public class PaymentRequestTests : PaymentTest
{
    private const string DESCRIPTION = "Plugins.Payments.GoPay.Payment.Description";

    #region Amount, currency, order number

    [Test]
    public async Task AsksForTheOrderTotalInTheCurrencyOfTheCustomer()
    {
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync(orderTotal: 123.45M);

        (await StartAsync(order)).Success.Should().BeTrue();

        var request = CreateRequests.Single();
        request.Method.Should().Be("POST");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/eshops/{GO_ID}/payments");

        var sent = SentPayment;
        sent.Properties().Select(property => property.Name).Should().BeEquivalentTo("amount", "currency", "order_number", "order_description", "customer", "callback");
        sent.Value<long>("amount").Should().Be(12345);
        sent.Value<string>("currency").Should().Be("USD");
        sent.Value<string>("order_number").Should().Be($"N-{order.Id}", "it is the order number the merchant and the customer see, not the identifier");
    }

    [Test]
    public async Task ChargesAnAcceptedCurrencyAtTheRateOfTheOrder()
    {
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["EUR"]);
        RespondCreated();
        var order = await CreatePaymentOrderAsync(orderTotal: 200M, customerCurrencyCode: "EUR", currencyRate: 0.9M);

        (await StartAsync(order)).Success.Should().BeTrue();

        SentPayment.Value<long>("amount").Should().Be(18000);
        SentPayment.Value<string>("currency").Should().Be("EUR");
    }

    [Test]
    public async Task ChargesTheFallbackCurrencyAtTheRateOfTheShop()
    {
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });
        RespondCreated();
        var rate = (await GetService<ICurrencyService>().GetCurrencyByCodeAsync("EUR")).Rate;
        var order = await CreatePaymentOrderAsync(orderTotal: 100M);

        (await StartAsync(order)).Success.Should().BeTrue();

        SentPayment.Value<long>("amount").Should().Be(decimal.ToInt64(Math.Round(100M * rate, 2) * 100));
        SentPayment.Value<string>("currency").Should().Be("EUR");
    }

    [Test]
    public async Task ComputesTheAmountFromTheStoredOrderNotFromTheOneHandedOver()
    {
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["EUR"]);
        RespondCreated();
        var order = await CreatePaymentOrderAsync(orderTotal: 200M, customerCurrencyCode: "EUR", currencyRate: 0.9M);

        //what a multi-step checkout hands over: the same order with values that are not the stored ones
        var handedOver = new Order
        {
            Id = order.Id,
            StoreId = order.StoreId,
            CustomOrderNumber = "not the stored number",
            OrderTotal = 999M,
            CustomerCurrencyCode = "EUR",
            CurrencyRate = 0.912345678M,
            BillingAddressId = order.BillingAddressId,
            CustomerLanguageId = order.CustomerLanguageId,
            PaymentMethodSystemName = order.PaymentMethodSystemName
        };

        var result = await StartAsync(handedOver);

        result.Success.Should().BeTrue();
        SentPayment.Value<long>("amount").Should().Be(18000);
        SentPayment.Value<string>("order_number").Should().Be($"N-{order.Id}");
        result.Payment.AmountInMinorUnits.Should().Be(18000);
        result.Payment.Rate.Should().Be(0.9M);
    }

    #endregion

    #region Description

    [Test]
    public async Task DescribesThePaymentInTheLanguageOfTheCustomer()
    {
        var czech = await AddCzechLanguageAsync();
        await InstallTextsAsync();
        await ConfigureAsync();

        RespondCreated();
        var englishOrder = await CreatePaymentOrderAsync();
        await StartAsync(englishOrder);
        SentPayment.Value<string>("order_description").Should().Be($"Payment for order number: N-{englishOrder.Id}");

        //the access token is kept, so only the payment is asked for
        Respond(System.Net.HttpStatusCode.Created, "payment-created");
        var czechOrder = await CreatePaymentOrderAsync(languageId: czech.Id);
        await StartAsync(czechOrder);
        JObject.Parse(CreateRequests.Last().Body).Value<string>("order_description").Should().Be($"Platba za objednávku číslo: N-{czechOrder.Id}");
    }

    [Test]
    public async Task DescribesThePaymentWithTheTextTheMerchantEdited()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync();
        await GetService<ILocalizationService>().AddOrUpdateLocaleResourceAsync(
            new Dictionary<string, string> { [DESCRIPTION] = "Order {0} at Example Shop" }, order.CustomerLanguageId);

        await StartAsync(order);

        SentPayment.Value<string>("order_description").Should().Be($"Order N-{order.Id} at Example Shop");
    }

    [Test]
    public async Task DescribesThePaymentInEnglishWhenTheLanguageHasNoText()
    {
        //the texts are not in the shop at all, as for a language added after the plugin was installed
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync();

        (await StartAsync(order)).Success.Should().BeTrue();

        SentPayment.Value<string>("order_description").Should().Be($"Payment for order number: N-{order.Id}");
    }

    [Test]
    public async Task DescribesThePaymentInEnglishWhenTheEditedTextCannotBeUsed()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync();
        await GetService<ILocalizationService>().AddOrUpdateLocaleResourceAsync(
            new Dictionary<string, string> { [DESCRIPTION] = "Order {0} {1} {" }, order.CustomerLanguageId);

        (await StartAsync(order)).Success.Should().BeTrue();

        SentPayment.Value<string>("order_description").Should().Be($"Payment for order number: N-{order.Id}");
    }

    #endregion

    #region Customer

    [Test]
    public async Task TellsGoPayOnlyTheBillingAddressOfTheCustomer()
    {
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync();

        await StartAsync(order);

        var customer = (JObject)SentPayment["customer"];
        customer.Properties().ToDictionary(property => property.Name, property => property.Value.Value<string>()).Should().BeEquivalentTo(new Dictionary<string, string>
        {
            ["email"] = EMAIL,
            ["first_name"] = "Jana",
            ["last_name"] = LAST_NAME,
            ["phone_number"] = "+420777123456",
            ["street"] = "Dlouhá 12",
            ["city"] = "Praha",
            ["postal_code"] = "110 00",
            ["country_code"] = "CZE"
        });

        //nothing else of the address, of the customer account or of the request
        var body = CreateRequests.Single().Body;
        body.Should().NotContain("Firma").And.NotContain("Zadní trakt").And.NotContain("Okres").And.NotContain("222 000 111")
            .And.NotContain(Nop.Tests.NopTestsDefaults.AdminEmail);
        SentPayment.Descendants().OfType<JProperty>().Select(property => property.Name).Should().NotContain("customer_id").And.NotContain("additional_params");
    }

    [Test]
    public async Task LeavesOutWhatTheBillingAddressDoesNotHave()
    {
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync(changeAddress: address =>
        {
            address.FirstName = "  ";
            address.City = null;
            address.ZipPostalCode = string.Empty;
            address.CountryId = null;
            address.PhoneNumber = null;
            address.LastName = new string('n', 300);
            address.Address1 = $"  {new string('s', 200)}  ";
        });

        await StartAsync(order);

        var customer = (JObject)SentPayment["customer"];
        customer.Properties().Select(property => property.Name).Should().BeEquivalentTo("email", "last_name", "street");
        customer.Value<string>("last_name").Should().Be(new string('n', 256), "GoPay takes at most 256 characters of a name");
        customer.Value<string>("street").Should().Be(new string('s', 128), "GoPay takes at most 128 characters of the other values");
    }

    [TestCase("+420 777 123 456", "+420777123456")]
    [TestCase("+420777123456", "+420777123456")]
    [TestCase("  +420-777-123-456 ", "+420777123456")]
    [TestCase("(+420) 777.123.456", "+420777123456")]
    [TestCase("+1 (555) 010-9999", "+15550109999")]
    [TestCase("00420 777 123 456", "+420777123456")]
    [TestCase("00 420 777 123 456", "+420777123456")]
    [TestCase("0042/0777123456", "+420777123456")]
    public async Task SendsAPhoneNumberThatIsInTheInternationalFormat(string phoneNumber, string sent)
    {
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync(changeAddress: address => address.PhoneNumber = phoneNumber);

        await StartAsync(order);

        SentPayment["customer"].Value<string>("phone_number").Should().Be(sent);
    }

    [TestCase("777 123 456", Description = "no country prefix")]
    [TestCase("0777 123 456", Description = "national format")]
    [TestCase("420777123456", Description = "a prefix without + or 00 cannot be told from a national number")]
    [TestCase("+420 777 123 456 ext. 5", Description = "letters")]
    [TestCase("+420 777 123 + 456", Description = "a second plus")]
    [TestCase("+0420777123456", Description = "no country prefix starts with a zero")]
    [TestCase("000420777123456", Description = "three zeros")]
    [TestCase("+1234567890123456", Description = "more than fifteen digits")]
    [TestCase("+", Description = "no digits")]
    [TestCase("00", Description = "no digits")]
    [TestCase("   ", Description = "empty")]
    [TestCase("", Description = "empty")]
    [TestCase(null, Description = "none")]
    public async Task LeavesOutAPhoneNumberThatIsNotInTheInternationalFormat(string phoneNumber)
    {
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync(changeAddress: address => address.PhoneNumber = phoneNumber);

        (await StartAsync(order)).Success.Should().BeTrue();

        ((JObject)SentPayment["customer"]).ContainsKey("phone_number").Should().BeFalse("no prefix is guessed");
    }

    #endregion

    #region Addresses and settings of the order's store

    [TestCase("https://second.example.com")]
    [TestCase("https://second.example.com/")]
    [TestCase(" https://second.example.com// ")]
    public async Task ReturnAndNotificationAddressesAreOnTheStoreOfTheOrderWhateverHostTheRequestCameTo(string storeUrl)
    {
        await ConfigureAsync();
        RespondCreated();
        var store = await AddStoreAsync(storeUrl);
        var order = await CreatePaymentOrderAsync(storeId: store.Id);

        //the request came to another store, on another host
        var currentStore = await GetService<IStoreContext>().GetCurrentStoreAsync();
        currentStore.Id.Should().NotBe(store.Id);
        var requestHost = GetService<IHttpContextAccessor>().HttpContext.Request.Host.Value;
        requestHost.Should().NotBeNullOrEmpty().And.NotBe("second.example.com");

        (await StartAsync(order)).Success.Should().BeTrue();

        var callback = (JObject)SentPayment["callback"];
        callback.Properties().Select(property => property.Name).Should().BeEquivalentTo("return_url", "notification_url");
        callback.Value<string>("return_url").Should().Be("https://second.example.com/Plugins/GoPay/Return");
        callback.Value<string>("notification_url").Should().Be("https://second.example.com/Plugins/GoPay/Notification");
        CreateRequests.Single().Body.Should().NotContain(requestHost);
    }

    [Test]
    public async Task AddressesKeepThePathOfAStoreThatIsNotAtTheRootOfItsDomain()
    {
        await ConfigureAsync();
        RespondCreated();
        var store = await AddStoreAsync("https://second.example.com/shop/");
        var order = await CreatePaymentOrderAsync(storeId: store.Id);

        await StartAsync(order);

        SentPayment["callback"].Value<string>("return_url").Should().Be("https://second.example.com/shop/Plugins/GoPay/Return");
        SentPayment["callback"].Value<string>("notification_url").Should().Be("https://second.example.com/shop/Plugins/GoPay/Notification");
    }

    [Test]
    public async Task UsesTheEnvironmentAndTheCredentialsOfTheStoreOfTheOrder()
    {
        //all stores: the test environment; the second store: production with its own GoID
        await ConfigureAsync();
        var store = await AddStoreAsync("https://second.example.com/");
        await ConfigureAsync(settings =>
        {
            settings.UseProduction = true;
            settings.ProductionGoId = "8999999999";
            settings.ProductionClientId = "production-client";
            settings.ProductionClientSecret = ApiFixtures.CLIENT_SECRET;
        }, store.Id);
        RespondCreated();
        var order = await CreatePaymentOrderAsync(storeId: store.Id);

        var result = await StartAsync(order);

        result.Success.Should().BeTrue();
        Context.Http.Requests.Should().OnlyContain(request => request.Uri.AbsoluteUri.StartsWith(ApiFixtures.PRODUCTION_URL));
        CreateRequests.Single().Uri.AbsoluteUri.Should().Be($"{ApiFixtures.PRODUCTION_URL}/eshops/8999999999/payments");
        result.Payment.IsProduction.Should().BeTrue();
        result.Payment.GoId.Should().Be("8999999999");
        result.Payment.StoreId.Should().Be(store.Id);
    }

    #endregion
}
