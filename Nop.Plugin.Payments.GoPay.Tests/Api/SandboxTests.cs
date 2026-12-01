using System.Text;
using AwesomeAssertions;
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
        _httpClient = new HttpClient();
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

        var accessToken = await _client.GetAccessTokenAsync(_credentials);
        Note($"token_type \"{accessToken.TokenType}\", expires_in {accessToken.ExpiresIn}, scope \"{accessToken.Scope}\"");
        accessToken.ExpiresIn.Should().BeInRange(1, 900, "the documentation gives fifteen minutes");
        _recorder.Records.Should().HaveCount(1, "the token of the check serves the next call");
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

    #endregion

    #region Payments

    [Test]
    public async Task PaymentIsCreatedReadAndCancelled()
    {
        var request = PaymentRequest();

        var created = await _client.CreatePaymentAsync(_credentials, request);
        Note($"created {created.Id}, state {created.State}, gw_url {created.GatewayUrl}");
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
            read.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
            read.Charge.Should().BeNull("nobody tried to pay");
        }
        finally
        {
            await _client.CancelPaymentAsync(_credentials, created.Id);
        }

        var cancelled = await _client.GetPaymentAsync(_credentials, created.Id);
        Note($"after DELETE: state {cancelled.State}, charge {cancelled.Charge?.State}");
        cancelled.State.Should().Be(GoPayDefaults.PaymentState.CANCELED);

        var again = () => _client.CancelPaymentAsync(_credentials, created.Id);
        var refusal = (await again.Should().ThrowAsync<GoPayApiException>()).Which;
        Note($"second DELETE: {refusal.GoPayDetails}");
        refusal.StatusCode.Should().Be(409);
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

        //GoPay does not say how soon an event is in the log
        IList<EventDetails> events = [];
        for (var attempt = 0; attempt < 10 && !events.Any(goPayEvent => goPayEvent.Data?.PaymentId == payment.Id); attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            events = await _client.GetEventsAsync(_credentials, startedOnUtc);
        }

        var cancelled = events.FirstOrDefault(goPayEvent => goPayEvent.Data?.PaymentId == payment.Id);
        Note(cancelled is null ? "no event for the cancelled payment within 20 seconds" : $"event {cancelled.Type} occurred at {cancelled.OccurredAt:O}");
        cancelled.Should().NotBeNull();
        cancelled.Type.Should().Be("payments.canceled");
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
}
