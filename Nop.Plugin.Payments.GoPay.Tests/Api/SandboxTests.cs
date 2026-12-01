using System.Text;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// The client against GoPay's real sandbox. Run on demand ("test sandbox"); skipped unless GOPAY_TEST_GOID,
/// GOPAY_TEST_CLIENT_ID and GOPAY_TEST_CLIENT_SECRET are set. Every test writes what was sent and what GoPay answered,
/// redacted and with the GoID and the Client ID replaced, to TestResults/Sandbox/{test}.txt of the test project:
/// the source of the recorded answers in Api/Fixtures and of the answers to the open questions 1, 5 and 7 of the plan.
/// The tests named Experiment do not judge GoPay's answer, they record it. Payments created here are cancelled again
/// </summary>
[TestFixture]
[Category("Sandbox")]
public class SandboxTests
{
    private const string GO_ID_VARIABLE = "GOPAY_TEST_GOID";
    private const string CLIENT_ID_VARIABLE = "GOPAY_TEST_CLIENT_ID";
    private const string CLIENT_SECRET_VARIABLE = "GOPAY_TEST_CLIENT_SECRET";

    private CapturingHandler _capture;
    private HttpClient _httpClient;
    private GoPayTokenCache _tokenCache;
    private RecordingExchangeRecorder _recorder;
    private TestGoPayHttpClient _client;
    private GoPayCredentials _credentials;
    private StringBuilder _findings;

    #region Set up

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        _capture = new CapturingHandler();
        _httpClient = new HttpClient(_capture);
        _tokenCache = new GoPayTokenCache();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _httpClient?.Dispose();
    }

    [SetUp]
    public void SetUp()
    {
        _recorder = null;
        var goId = Environment.GetEnvironmentVariable(GO_ID_VARIABLE);
        var clientId = Environment.GetEnvironmentVariable(CLIENT_ID_VARIABLE);
        var clientSecret = Environment.GetEnvironmentVariable(CLIENT_SECRET_VARIABLE);
        if (string.IsNullOrWhiteSpace(goId) || string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            Assert.Ignore($"{GO_ID_VARIABLE}, {CLIENT_ID_VARIABLE} and {CLIENT_SECRET_VARIABLE} are not set: GoPay's sandbox is not called");

        _credentials = new GoPayCredentials(false, goId, clientId, clientSecret, true);
        _recorder = new RecordingExchangeRecorder();
        _client = CreateClient(_tokenCache);
        _findings = new StringBuilder();
    }

    [TearDown]
    public void TearDown()
    {
        if (_recorder is null || (_recorder.Records.Count == 0 && _findings.Length == 0))
            return;

        var text = new StringBuilder();
        text.AppendLine($"# {TestContext.CurrentContext.Test.Name}, {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC, documentation release {GoPayDefaults.DocumentationRelease}");
        text.AppendLine(_findings.ToString());
        foreach (var record in _recorder.Records)
        {
            text.AppendLine($"## {record.Method} {record.Path} -> {record.StatusCode?.ToString() ?? "no answer"} in {record.DurationMilliseconds} ms");
            text.AppendLine(record.RequestContent);
            text.AppendLine("--");
            text.AppendLine(record.ResponseContent ?? record.Error);
            text.AppendLine();
        }

        //the account is not named in what is kept
        var recorded = text.ToString()
            .Replace(_credentials.GoId, ApiFixtures.GO_ID)
            .Replace(_credentials.ClientId, ApiFixtures.CLIENT_ID);

        var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "TestResults", "Sandbox"));
        Directory.CreateDirectory(directory);
        var fileName = string.Concat(TestContext.CurrentContext.Test.Name.Select(character => char.IsLetterOrDigit(character) ? character : '_'));
        File.WriteAllText(Path.Combine(directory, $"{fileName}.txt"), recorded);
        TestContext.Out.WriteLine(recorded);

        //LOG-2 on real answers
        recorded.Should().NotContain(_credentials.ClientSecret);
        _recorder.Everything.Should().NotContain("eyJ", "an access token is never handed to the recorder");
    }

    #endregion

    #region Utilities

    private TestGoPayHttpClient CreateClient(GoPayTokenCache tokenCache)
    {
        return new TestGoPayHttpClient(tokenCache, _httpClient, _recorder);
    }

    private static PaymentCreateRequest PaymentRequest(long amount = 10000, string currency = "CZK", string orderNumber = null, string orderDescription = "Test order")
    {
        return new PaymentCreateRequest
        {
            Amount = amount,
            Currency = currency,
            OrderNumber = orderNumber ?? DateTime.UtcNow.ToString("yyyyMMddHHmmssfff"),
            OrderDescription = orderDescription,
            Customer = new PaymentCustomer { Email = "john.doe@example.com", FirstName = "John", LastName = "Doe" },
            Callback = new PaymentCallback { ReturnUrl = "https://example.com/return" }
        };
    }

    private void Note(string finding)
    {
        _findings.AppendLine($"- {finding}");
    }

    /// <summary>
    /// Try to create a payment, write down how GoPay answered and cancel what was created
    /// </summary>
    private async Task<PaymentDetails> RecordCreateAsync(string what, PaymentCreateRequest request)
    {
        try
        {
            var payment = await _client.CreatePaymentAsync(_credentials, request);
            Note($"{what}: created, state {payment.State}, order_number \"{payment.OrderNumber}\", amount {payment.Amount} {payment.Currency}");
            await CancelQuietlyAsync(payment.Id);

            return payment;
        }
        catch (GoPayApiException exception)
        {
            Note($"{what}: refused, {exception.GoPayDetails}");

            return null;
        }
    }

    /// <summary>
    /// Describe a secret without showing it: its length and the kinds of its characters; what stands before the first underscore is kept
    /// </summary>
    private static string Shape(string secret)
    {
        if (string.IsNullOrEmpty(secret))
            return "none";

        var underscore = secret.IndexOf('_');
        var prefix = underscore is > 0 and < 6 ? secret[..(underscore + 1)] : string.Empty;
        var rest = secret[prefix.Length..];
        var kinds = new[]
        {
            rest.Any(char.IsAsciiLetterLower) ? "a-z" : null,
            rest.Any(char.IsAsciiLetterUpper) ? "A-Z" : null,
            rest.Any(char.IsAsciiDigit) ? "0-9" : null,
            rest.Any(character => !char.IsAsciiLetterOrDigit(character)) ? $"and \"{string.Concat(rest.Where(character => !char.IsAsciiLetterOrDigit(character)).Distinct().Order())}\"" : null
        };

        return $"\"{prefix}\" and {rest.Length} characters of {string.Join(' ', kinds.Where(kind => kind is not null))}";
    }

    private async Task CancelQuietlyAsync(string paymentId)
    {
        try
        {
            await _client.CancelPaymentAsync(_credentials, paymentId);
        }
        catch (GoPayApiException exception)
        {
            Note($"payment {paymentId} was not cancelled: {exception.GoPayDetails}");
        }
    }

    #endregion

    #region Access token

    [Test]
    public async Task CredentialsAreAcceptedWithAllFourScopes()
    {
        var result = await _client.CheckCredentialsAsync(_credentials);

        Note($"accepted {result.Accepted}, granted \"{result.GrantedScopes}\", missing \"{string.Join(' ', result.MissingScopes)}\", error {result.Error?.GoPayDetails}");
        result.Error.Should().BeNull();
        result.Accepted.Should().BeTrue();
        result.MissingScopes.Should().BeEmpty();
        result.GoIdChecked.Should().BeTrue();
        result.GoIdRejected.Should().BeFalse();

        var accessToken = await _client.GetAccessTokenAsync(_credentials);
        Note($"token_type \"{accessToken.TokenType}\", expires_in {accessToken.ExpiresIn}, scope \"{accessToken.Scope}\"");
        accessToken.ExpiresIn.Should().BeInRange(1, 900, "the documentation gives fifteen minutes");
        _recorder.Records.Select(record => record.Path.Split('?')[0]).Should().Equal(["/oauth2/token", $"/eshops/{_credentials.GoId}/events"],
            "the token of the check serves the next call");
    }

    [Test]
    public async Task WrongSecretIsRejectedWith401()
    {
        var wrong = new GoPayCredentials(false, _credentials.GoId, _credentials.ClientId, "cs_00000000000000000000000000000000", true);

        var result = await CreateClient(new GoPayTokenCache()).CheckCredentialsAsync(wrong);

        Note($"accepted {result.Accepted}, error {result.Error?.GoPayDetails}");
        result.Accepted.Should().BeFalse();
        result.Error.StatusCode.Should().Be(401);
        result.Error.Error.Should().NotBeNullOrEmpty("GoPay documents the same error body for every status");
    }

    /// <summary>
    /// Open question 1 of the plan: how does GoPay answer a scope that is not granted.
    /// card:read is documented as off by default; the other scope does not exist
    /// </summary>
    [TestCase("card:read")]
    [TestCase("plugin:invented")]
    public async Task Experiment1_ScopeThatIsNotGranted(string scope)
    {
        var client = CreateClient(new GoPayTokenCache());
        client.RequestedScopes = $"{GoPayDefaults.Scopes} {scope}";

        var result = await client.CheckCredentialsAsync(_credentials);

        Note($"asked for \"{client.RequestedScopes}\"");
        Note($"accepted {result.Accepted}, granted \"{result.GrantedScopes}\", missing \"{string.Join(' ', result.MissingScopes)}\", error {result.Error?.GoPayDetails}");
        Note(_recorder.Records.Count == 1
            ? "GoPay answered the request for all scopes with a token"
            : $"GoPay refused the request for all scopes (HTTP {_recorder.Records[0].StatusCode}); each scope was then asked for on its own");
        (result.Error?.NoAnswer ?? false).Should().BeFalse("GoPay has to be reachable for the experiment");
    }

    /// <summary>
    /// What the access token and the Client Secret really look like: the claims of the JWT (the documentation names them
    /// readable) and the form of the secrets, which the redactor recognises by their documented form
    /// </summary>
    [Test]
    public async Task Experiment_ClaimsOfTheAccessTokenAndFormOfTheSecrets()
    {
        var accessToken = await CreateClient(new GoPayTokenCache()).GetAccessTokenAsync(_credentials);

        var parts = accessToken.Token.Split('.');
        Note($"the access token has {parts.Length} parts separated by a dot and {accessToken.Token.Length} characters; it starts with \"{accessToken.Token[..3]}\"");
        foreach (var (name, part) in new[] { ("header", parts[0]), ("claims", parts.Length > 1 ? parts[1] : null) })
        {
            if (part is null)
                continue;

            var text = part.Replace('-', '+').Replace('_', '/');
            text = text.PadRight(text.Length + (4 - text.Length % 4) % 4, '=');
            var json = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(text)));
            foreach (var property in json.Properties())
            {
                var value = property.Value.ToString(Newtonsoft.Json.Formatting.None);
                Note($"{name}: {property.Name} = {(value.Length > 80 ? $"{value[..20]}... ({value.Length} characters)" : value)}");
            }
        }

        Note($"the Client Secret of the sandbox account has the form {Shape(_credentials.ClientSecret)}; documented: \"cs_\" and 32 alphanumeric characters");
        Note($"the Client ID has {_credentials.ClientId.Length} characters, digits only: {_credentials.ClientId.All(char.IsAsciiDigit)}; the GoID has {_credentials.GoId.Length} characters, digits only: {_credentials.GoId.All(char.IsAsciiDigit)}");
        accessToken.ExpiresIn.Should().BePositive();
    }

    /// <summary>
    /// How GoPay answers a call with an access token it does not accept, and that the client gets over it with a new token
    /// </summary>
    [Test]
    public async Task AccessTokenThatGoPayDoesNotAcceptIsRenewedOnce()
    {
        var tokenCache = new GoPayTokenCache();
        tokenCache.Set(_credentials, new AccessToken { Token = "not-an-access-token", ExpiresIn = 900, ObtainedOnUtc = DateTime.UtcNow });
        var client = CreateClient(tokenCache);

        var events = await client.GetEventsAsync(_credentials, DateTime.UtcNow.AddMinutes(-1));

        Note($"statuses: {string.Join(", ", _recorder.Records.Select(record => $"{record.Method} {record.Path.Split('?')[0]} {record.StatusCode}"))}; {events.Count} events");
        _recorder.Records.Select(record => record.StatusCode).Should().Equal(401, 200, 200);
    }

    /// <summary>
    /// How GoPay answers a call the access token has no scope for
    /// </summary>
    [Test]
    public async Task Experiment_CallWithoutTheScopeItNeeds()
    {
        var client = CreateClient(new GoPayTokenCache());
        client.RequestedScopes = "payment:read";

        var action = () => client.GetEventsAsync(_credentials, DateTime.UtcNow.AddMinutes(-1));

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        Note($"event log read with a token of the scope payment:read only: {exception.GoPayDetails}");
    }

    /// <summary>
    /// Requirement CFG-3: what does GoPay answer for a GoID that does not belong to the Client ID and the Client Secret.
    /// The GoIDs are invented, none is derived from the real one
    /// </summary>
    [TestCase("8123456789")]
    [TestCase("1")]
    [TestCase("abc")]
    public async Task Experiment_GoIdThatDoesNotBelongToTheCredentials(string goId)
    {
        if (goId == _credentials.GoId)
            Assert.Ignore("the invented GoID is the real one");

        var wrong = new GoPayCredentials(false, goId, _credentials.ClientId, _credentials.ClientSecret, true);

        var result = await CreateClient(new GoPayTokenCache()).CheckCredentialsAsync(wrong);

        Note($"GoID \"{goId}\": accepted {result.Accepted}, GoID checked {result.GoIdChecked}, GoID rejected {result.GoIdRejected}, error {result.Error?.GoPayDetails}");
        (result.Error?.NoAnswer ?? false).Should().BeFalse("GoPay has to be reachable for the experiment");
        result.Accepted.Should().BeFalse();
        result.GoIdRejected.Should().BeTrue();
    }

    #endregion

    #region Payments

    /// <summary>
    /// The payment of the documentation's example, with everything the plugin sends. What GoPay answers is compared with what
    /// was sent, because the recorded answers keep the contact data masked
    /// </summary>
    [Test]
    public async Task PaymentIsCreatedReadAndCancelled()
    {
        var request = ApiFixtures.PaymentRequest();
        request.OrderNumber = DateTime.UtcNow.ToString("yyyyMMddHHmmssfff");

        var created = await _client.CreatePaymentAsync(_credentials, request);
        var createdJson = JObject.Parse(_capture.LastContent);
        Note($"created {created.Id}, state {created.State}, gw_url {created.GatewayUrl}");
        Note($"fields of the answer to POST: {string.Join(", ", createdJson.Properties().Select(property => property.Name))}");
        Note($"payment_secret has the form {Shape(createdJson.Value<string>("payment_secret"))}; documented: \"ps_\" and 32 characters");
        Note($"customer comes back as sent: {JToken.DeepEquals(createdJson["customer"], JObject.FromObject(request.Customer, new Newtonsoft.Json.JsonSerializer { NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore }))}; its fields: {string.Join(", ", ((JObject)createdJson["customer"]).Properties().Select(property => property.Name))}");
        try
        {
            created.Id.Should().NotBeNullOrEmpty();
            created.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
            created.Amount.Should().Be(request.Amount);
            created.Currency.Should().Be(request.Currency);
            created.OrderNumber.Should().Be(request.OrderNumber);
            created.GatewayUrl.Should().StartWith("https://");
            created.Json.Should().NotContain("payment_secret");

            var read = await _client.GetPaymentAsync(_credentials, created.Id);
            var readJson = JObject.Parse(_capture.LastContent);
            Note($"fields of the answer to GET: {string.Join(", ", readJson.Properties().Select(property => property.Name))}; the same as the answer to POST: {JToken.DeepEquals(createdJson, readJson)}");
            read.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
            read.Charge.Should().BeNull("nobody tried to pay");
        }
        finally
        {
            await _client.CancelPaymentAsync(_credentials, created.Id);
        }

        var cancelled = await _client.GetPaymentAsync(_credentials, created.Id);
        Note($"after DELETE: state {cancelled.State}, charge {cancelled.Charge?.State}; fields: {string.Join(", ", JObject.Parse(_capture.LastContent).Properties().Select(property => property.Name))}");
        cancelled.State.Should().Be(GoPayDefaults.PaymentState.CANCELED);

        var again = () => _client.CancelPaymentAsync(_credentials, created.Id);
        var refusal = (await again.Should().ThrowAsync<GoPayApiException>()).Which;
        Note($"second DELETE: {refusal.GoPayDetails}");
        refusal.StatusCode.Should().Be(409);
    }

    /// <summary>
    /// What GoPay answers to addresses and amounts the documentation says it refuses
    /// </summary>
    [Test]
    public async Task Experiment_RefusedPayments()
    {
        var plainReturn = PaymentRequest();
        plainReturn.Callback.ReturnUrl = "http://example.com/return";
        await RecordCreateAsync("return_url without HTTPS", plainReturn);

        var plainNotification = PaymentRequest();
        plainNotification.Callback.NotificationUrl = "http://example.com/notify";
        await RecordCreateAsync("notification_url without HTTPS", plainNotification);

        await RecordCreateAsync("amount -1", PaymentRequest(amount: -1));

        var noReturn = PaymentRequest();
        noReturn.Callback = null;
        await RecordCreateAsync("no callback", noReturn);
    }

    [Test]
    public async Task UnknownPaymentIs404()
    {
        var action = () => _client.GetPaymentAsync(_credentials, "999999999999");

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        Note(exception.GoPayDetails);
        exception.StatusCode.Should().Be(404);
    }

    [Test]
    public async Task PaymentWithoutACustomerEmailIs400()
    {
        var request = PaymentRequest();
        request.Customer.Email = null;

        var action = () => _client.CreatePaymentAsync(_credentials, request);

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        Note(exception.GoPayDetails);
        exception.StatusCode.Should().Be(400);
    }

    /// <summary>
    /// Open question 5 of the plan: which characters does GoPay accept in the order number and in the description
    /// (the documentation says "alphanumeric characters" for both)
    /// </summary>
    [Test]
    public async Task Experiment5_CharactersOfOrderNumberAndDescription()
    {
        var number = DateTime.UtcNow.ToString("HHmmss");

        var dash = await RecordCreateAsync("order number with a dash", PaymentRequest(orderNumber: $"GP-{number}-1"));
        if (dash is not null)
            Note($"order number with a dash came back as \"{dash.OrderNumber}\"");

        await RecordCreateAsync("description with diacritics and a colon", PaymentRequest(orderDescription: $"Objednávka č. {number}: žluťoučký kůň"));
        await RecordCreateAsync("order number with a slash, a dot and a space", PaymentRequest(orderNumber: $"GP/{number}.1 a"));
        await RecordCreateAsync("order number with diacritics", PaymentRequest(orderNumber: $"Objednávka{number}"));
    }

    /// <summary>
    /// Open question 7 of the plan, first half: how does GoPay answer a currency the contract of the eshop does not cover
    /// </summary>
    [TestCase("CZK")]
    [TestCase("EUR")]
    [TestCase("PLN")]
    [TestCase("USD")]
    [TestCase("GBP")]
    [TestCase("HUF")]
    [TestCase("RON")]
    public async Task Experiment7_PaymentInEachCurrency(string currency)
    {
        GoPayDefaults.SupportedCurrencies.Should().Contain(currency);

        await RecordCreateAsync($"100.00 {currency}", PaymentRequest(currency: currency));
    }

    /// <summary>
    /// Open question 7 of the plan, second half: how does GoPay answer an amount over a limit, and a currency it does not list
    /// </summary>
    [Test]
    public async Task Experiment7_AmountOverALimitAndUnknownCurrency()
    {
        await RecordCreateAsync("10 000 000.00 CZK", PaymentRequest(amount: 1_000_000_000));
        await RecordCreateAsync("100.00 CHF, a currency GoPay does not list", PaymentRequest(currency: "CHF"));
        await RecordCreateAsync("0.00 CZK", PaymentRequest(amount: 0));
    }

    #endregion

    #region Events

    [Test]
    public async Task EventLogIsReadToTheEnd()
    {
        var events = await _client.GetEventsAsync(_credentials, DateTime.UtcNow.AddDays(-7));

        Note($"{events.Count} events in {_recorder.Records.Count(record => record.Path.Contains("/events"))} pages; types: {string.Join(", ", events.Select(goPayEvent => goPayEvent.Type).Distinct())}");
        events.Should().OnlyContain(goPayEvent => !string.IsNullOrEmpty(goPayEvent.Id) && !string.IsNullOrEmpty(goPayEvent.Type) && goPayEvent.OccurredAt > DateTime.UtcNow.AddDays(-8));
        events.Select(goPayEvent => goPayEvent.Id).Should().OnlyHaveUniqueItems();
    }

    [Test]
    public async Task CancelledPaymentIsInTheEventLog()
    {
        var startedOnUtc = DateTime.UtcNow.AddMinutes(-1);
        var payment = await _client.CreatePaymentAsync(_credentials, PaymentRequest());
        await _client.CancelPaymentAsync(_credentials, payment.Id);
        var cancelledOnUtc = DateTime.UtcNow;

        //GoPay does not say how soon an event is in the log: asked at once, then every second
        IList<EventDetails> events = [];
        var foundAfter = TimeSpan.Zero;
        for (var attempt = 0; attempt < 15; attempt++)
        {
            if (attempt > 0)
                await Task.Delay(TimeSpan.FromSeconds(1));

            events = await _client.GetEventsAsync(_credentials, startedOnUtc);
            foundAfter = DateTime.UtcNow - cancelledOnUtc;
            if (events.Any(goPayEvent => goPayEvent.Data?.PaymentId == payment.Id))
                break;
        }

        var ofPayment = events.Where(goPayEvent => goPayEvent.Data?.PaymentId == payment.Id).ToList();
        Note(ofPayment.Count == 0
            ? "no event for the cancelled payment within 15 seconds"
            : $"events of the payment: {string.Join(", ", ofPayment.Select(goPayEvent => $"{goPayEvent.Type} at {goPayEvent.OccurredAt:O}"))}; in the log {foundAfter.TotalMilliseconds:0} ms after the answer to DELETE");
        ofPayment.Should().ContainSingle("creating a payment is not an event");
        ofPayment[0].Type.Should().Be("payments.canceled");
    }

    /// <summary>
    /// The address of the next page as GoPay really sends it; the client follows it to the end
    /// </summary>
    [Test]
    public async Task EventLogIsReadPageByPage()
    {
        var whole = await _client.GetEventsAsync(_credentials, DateTime.UtcNow.AddHours(-2));
        if (whole.Count < 4)
            Assert.Ignore("fewer than four events in the last two hours: run the other sandbox tests first");

        var client = CreateClient(_tokenCache);
        client.PageSize = (whole.Count + 2) / 3;
        var firstRecord = _recorder.Records.Count;

        var paged = await client.GetEventsAsync(_credentials, DateTime.UtcNow.AddHours(-2));

        var pages = _recorder.Records.Skip(firstRecord).ToList();
        Note($"{whole.Count} events in one page; {paged.Count} events in {pages.Count} pages of {client.PageSize}");
        foreach (var page in pages.Skip(1))
            Note($"followed {page.Path}");
        pages.Count.Should().BeGreaterThan(1);
        paged.Select(goPayEvent => goPayEvent.Id).Should().OnlyHaveUniqueItems();
        paged.Select(goPayEvent => goPayEvent.Id).Should().Contain(whole.Select(goPayEvent => goPayEvent.Id));
        paged.Select(goPayEvent => goPayEvent.OccurredAt).Should().BeInDescendingOrder("GoPay returns the newest first");
    }

    [Test]
    public async Task UnknownEventTypeIs400()
    {
        var action = () => _client.GetEventsAsync(_credentials, DateTime.UtcNow.AddHours(-1), "plugin.invented");

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        Note(exception.GoPayDetails);
        exception.StatusCode.Should().Be(400);
    }

    #endregion

    #region Nested classes

    /// <summary>
    /// Keeps the content of the last answer in memory, for what the client drops on purpose; nothing of it is written anywhere
    /// </summary>
    private sealed class CapturingHandler : DelegatingHandler
    {
        public CapturingHandler() : base(new HttpClientHandler())
        {
        }

        public string LastContent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Content is not null)
            {
                await response.Content.LoadIntoBufferAsync(cancellationToken);
                LastContent = await response.Content.ReadAsStringAsync(cancellationToken);
            }

            return response;
        }
    }

    #endregion
}
