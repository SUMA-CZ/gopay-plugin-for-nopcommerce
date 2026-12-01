using System.Net;
using System.Text;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services.Api;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// The access token: how it is asked for, how long it is reused, when it is renewed (Q-4)
/// </summary>
[TestFixture]
public class AccessTokenTests : GoPayClientTest
{
    [Test]
    public async Task TokenIsRequestedWithBasicCredentialsAndAllFourScopes()
    {
        RespondToken();

        var accessToken = await Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        var request = Http.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be("POST");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/oauth2/token");
        request.Authorization.Should().Be($"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ApiFixtures.CLIENT_ID}:{ApiFixtures.CLIENT_SECRET}"))}");
        request.ContentType.Should().Be("application/x-www-form-urlencoded");
        request.Body.Should().Be("grant_type=client_credentials&scope=payment%3Aread%20payment%3Awrite%20event%3Aread%20shared%3Aread");
        request.UserAgent.Should().Be(GoPayDefaults.UserAgent);

        accessToken.Token.Should().Be(ApiFixtures.AccessToken);
        accessToken.TokenType.Should().Be("bearer");
        accessToken.Scope.Should().Be(GoPayDefaults.Scopes);
        accessToken.ExpiresIn.Should().Be(900);
        accessToken.ObtainedOnUtc.Should().Be(Start);
        accessToken.ExpiresOnUtc.Should().Be(Start.AddMinutes(15));
    }

    [Test]
    public async Task ProductionCredentialsAskTheProductionAddress()
    {
        RespondToken();

        await Client.GetAccessTokenAsync(ApiFixtures.Credentials(isProduction: true));

        Http.Requests.Should().ContainSingle().Which.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.PRODUCTION_URL}/oauth2/token");
    }

    [Test]
    public async Task ObtainedTokenIsReportedToTheRecorderWithoutTheTokenItself()
    {
        RespondToken();

        await Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        var reported = Recorder.Tokens.Should().ContainSingle().Subject;
        reported.Credentials.AccountKey.Should().Be($"test:{ApiFixtures.GO_ID}");
        reported.GrantedScopes.Should().Be(GoPayDefaults.Scopes);
        reported.ObtainedOnUtc.Should().Be(Start);
        reported.ExpiresOnUtc.Should().Be(Start.AddMinutes(15));
    }

    [Test]
    public async Task TokenIsReusedUntilTheRenewalMarginBeforeItExpires()
    {
        RespondToken();
        RespondToken();
        var credentials = ApiFixtures.Credentials();
        var lastSecondOfUse = Start.AddMinutes(15) - GoPayDefaults.TokenRenewalMargin - TimeSpan.FromSeconds(1);

        var first = await Client.GetAccessTokenAsync(credentials);
        Client.Now = lastSecondOfUse;
        var reused = await Client.GetAccessTokenAsync(credentials);

        reused.Should().BeSameAs(first);
        Http.Requests.Should().HaveCount(1, "a valid token is not asked for again");

        Client.Now = lastSecondOfUse.AddSeconds(1);
        var renewed = await Client.GetAccessTokenAsync(credentials);

        renewed.Should().NotBeSameAs(first);
        renewed.ObtainedOnUtc.Should().Be(Client.Now.Value);
        Http.Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task TokenIsHeldByTheApplicationNotByOneClient()
    {
        RespondToken();
        var credentials = ApiFixtures.Credentials();

        var first = await Client.GetAccessTokenAsync(credentials);
        var second = await CreateClient(Http).GetAccessTokenAsync(credentials);

        second.Should().BeSameAs(first, "the client is built for every request of the shop, the token cache lives as long as the application");
        Http.Requests.Should().HaveCount(1);
    }

    [Test]
    public async Task TokenIsHeldPerEnvironmentAndClientId()
    {
        RespondToken();
        RespondToken();
        RespondToken();

        await Client.GetAccessTokenAsync(ApiFixtures.Credentials());
        await Client.GetAccessTokenAsync(ApiFixtures.Credentials(goId: "8999999999"));
        Http.Requests.Should().HaveCount(1, "the token belongs to the Client ID, whatever the GoID");

        await Client.GetAccessTokenAsync(ApiFixtures.Credentials(isProduction: true));
        Http.Requests.Should().HaveCount(2, "the other environment has its own token");

        await Client.GetAccessTokenAsync(ApiFixtures.Credentials(clientId: "1999999999"));
        Http.Requests.Should().HaveCount(3, "another Client ID has its own token");

        await Client.GetAccessTokenAsync(ApiFixtures.Credentials());
        await Client.GetAccessTokenAsync(ApiFixtures.Credentials(isProduction: true));
        await Client.GetAccessTokenAsync(ApiFixtures.Credentials(clientId: "1999999999"));
        Http.Requests.Should().HaveCount(3);
    }

    [Test]
    public async Task TokenObtainedWithAnotherSecretIsNotUsed()
    {
        RespondToken();
        Respond(HttpStatusCode.Unauthorized, "error-401");

        await Client.GetAccessTokenAsync(ApiFixtures.Credentials());
        var action = () => Client.GetAccessTokenAsync(ApiFixtures.Credentials(clientSecret: "cs_00000000000000000000000000000000"));

        (await action.Should().ThrowAsync<GoPayApiException>()).Which.CredentialsRejected.Should().BeTrue();
        Http.Requests.Should().HaveCount(2, "a changed secret is checked with GoPay, not served from the cache");
    }

    [Test]
    public async Task ForcedTokenIsAlwaysNew()
    {
        RespondToken();
        RespondToken();
        var credentials = ApiFixtures.Credentials();

        var first = await Client.GetAccessTokenAsync(credentials);
        var forced = await Client.GetAccessTokenAsync(credentials, true);
        var next = await Client.GetAccessTokenAsync(credentials);

        forced.Should().NotBeSameAs(first);
        next.Should().BeSameAs(forced);
        Http.Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task WrongSecretIsReportedWithGoPaysOwnWords()
    {
        Respond(HttpStatusCode.Unauthorized, "error-401");

        var action = () => Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(401);
        exception.CredentialsRejected.Should().BeTrue();
        exception.NoAnswer.Should().BeFalse();
        exception.Error.Should().Be("UNAUTHORIZED");
        exception.GoPayMessage.Should().Be("Invalid client credentials");
        exception.Detail.Should().Be("client_secret does not match client_id");
        exception.Path.Should().Be("/oauth2/token");
        exception.GoPayDetails.Should().Be("HTTP 401, UNAUTHORIZED, Invalid client credentials, client_secret does not match client_id");
        exception.Message.Should().Be("GoPay answered HTTP 401 to POST /oauth2/token: UNAUTHORIZED, Invalid client credentials, client_secret does not match client_id");
        TokenCache.Get(ApiFixtures.Credentials()).Should().BeNull();
        Recorder.Tokens.Should().BeEmpty();
    }

    [Test]
    public async Task RejectedCredentialsDropTheHeldToken()
    {
        RespondToken();
        Respond(HttpStatusCode.Unauthorized, "error-401");
        var credentials = ApiFixtures.Credentials();

        await Client.GetAccessTokenAsync(credentials);
        var action = () => Client.GetAccessTokenAsync(credentials, true);

        await action.Should().ThrowAsync<GoPayApiException>();
        TokenCache.Get(credentials).Should().BeNull();
    }

    [Test]
    public async Task ExpirationAndScopesAreReadFromTheTokenWhenTheAnswerLeavesThemOut()
    {
        var expiration = new DateTimeOffset(Start.AddMinutes(10)).ToUnixTimeSeconds();
        var jwt = ApiFixtures.Jwt($"{{\"sub\":\"{ApiFixtures.CLIENT_ID}\",\"scope\":\"payment:read payment:write\",\"exp\":{expiration},\"domain\":\"merchant\"}}");
        Http.Respond(HttpStatusCode.OK, $"{{\"access_token\":\"{jwt}\"}}");

        var accessToken = await Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        accessToken.ExpiresOnUtc.Should().Be(Start.AddMinutes(10));
        accessToken.Scope.Should().Be("payment:read payment:write");
    }

    [Test]
    public async Task ScopesWrittenAsAListInTheTokenAreRead()
    {
        var jwt = ApiFixtures.Jwt("{\"scope\":[\"payment:read\",\"event:read\"]}");
        Http.Respond(HttpStatusCode.OK, $"{{\"access_token\":\"{jwt}\",\"expires_in\":900}}");

        var accessToken = await Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        accessToken.Scope.Should().Be("payment:read event:read");
    }

    [Test]
    public async Task TokenWithoutKnownExpirationIsUsedOnceAndNotHeld()
    {
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"opaque-token-without-claims\",\"scope\":\"payment:read\"}");
        RespondToken();
        var credentials = ApiFixtures.Credentials();

        var first = await Client.GetAccessTokenAsync(credentials);
        var second = await Client.GetAccessTokenAsync(credentials);

        first.Token.Should().Be("opaque-token-without-claims");
        second.Token.Should().Be(ApiFixtures.AccessToken);
        Http.Requests.Should().HaveCount(2);
    }

    [TestCase("{}")]
    [TestCase("{\"access_token\":\"\"}")]
    [TestCase("[]")]
    [TestCase("<html>welcome</html>")]
    [TestCase("")]
    public async Task AnswerWithoutATokenIsAFailure(string content)
    {
        Http.Respond(HttpStatusCode.OK, content);

        var action = () => Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.StatusCode.Should().Be(200);
        exception.Message.Should().StartWith("GoPay's answer to POST /oauth2/token (HTTP 200) could not be read");
        TokenCache.Get(ApiFixtures.Credentials()).Should().BeNull();
    }

    [Test]
    public async Task UnreadableTokenAnswerDoesNotQuoteTheToken()
    {
        Http.Respond(HttpStatusCode.OK, $"{{\"access_token\":\"{ApiFixtures.AccessToken}\",\"expires_in\":{{\"seconds\":\"{ApiFixtures.AccessToken}\"}}}}");

        var action = () => Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        var exception = (await action.Should().ThrowAsync<GoPayApiException>()).Which;
        exception.ToString().Should().NotContain(ApiFixtures.AccessToken);
    }

    [TestCase(null, ApiFixtures.CLIENT_ID, ApiFixtures.CLIENT_SECRET)]
    [TestCase(ApiFixtures.GO_ID, " ", ApiFixtures.CLIENT_SECRET)]
    [TestCase(ApiFixtures.GO_ID, ApiFixtures.CLIENT_ID, "")]
    public async Task IncompleteCredentialsAreNotSentToGoPay(string goId, string clientId, string clientSecret)
    {
        var action = () => Client.GetAccessTokenAsync(new GoPayCredentials(false, goId, clientId, clientSecret));

        (await action.Should().ThrowAsync<GoPayApiException>()).Which.NoAnswer.Should().BeTrue();
        Http.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task CallersAtTheSameMomentMakeOneTokenRequest()
    {
        using var goPay = new HeldHttpMessageHandler();
        var credentials = ApiFixtures.Credentials();

        var first = CreateClient(goPay).GetAccessTokenAsync(credentials);
        var second = CreateClient(goPay).GetAccessTokenAsync(credentials);
        var third = CreateClient(goPay).GetAccessTokenAsync(credentials);
        await goPay.Asked;
        goPay.Answer(HttpStatusCode.OK, ApiFixtures.Read("token"));
        var tokens = await Task.WhenAll(first, second, third);

        goPay.RequestCount.Should().Be(1);
        tokens.Should().OnlyContain(token => ReferenceEquals(token, tokens[0]));
    }

    [Test]
    public async Task FailingRecorderDoesNotStopTheToken()
    {
        RespondToken();
        Recorder.Fails = true;

        var accessToken = await Client.GetAccessTokenAsync(ApiFixtures.Credentials());

        accessToken.Token.Should().Be(ApiFixtures.AccessToken);
    }
}
