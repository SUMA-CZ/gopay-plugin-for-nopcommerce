using System.Net;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services.Api;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// The check of the credentials the configuration page makes (CFG-3): accepted or not, which of the requested
/// scopes GoPay did not grant, and whether the GoID belongs to the Client ID and the Client Secret.
/// The sandbox refuses the whole request for an access token when one scope is unknown to it (400, "error-400-scope");
/// what it answers to a scope it knows and does not grant is not recorded, so a token with fewer scopes and a 403 are covered too.
/// The request for an access token does not carry the GoID: the newest event of the GoID is asked for after it
/// </summary>
[TestFixture]
public class CredentialsCheckTests : GoPayClientTest
{
    /// <summary>
    /// Queue GoPay's answer to the question about the GoID: the newest event (the last page of the recorded log has no next page)
    /// </summary>
    private void RespondGoIdKnown()
    {
        Respond(HttpStatusCode.OK, "events-recorded-page-3");
    }

    [Test]
    public async Task AcceptedCredentialsWithAllScopes()
    {
        RespondToken();
        RespondGoIdKnown();

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeTrue();
        result.GrantedScopes.Should().Be(GoPayDefaults.Scopes);
        result.MissingScopes.Should().BeEmpty();
        result.GoIdChecked.Should().BeTrue();
        result.GoIdRejected.Should().BeFalse();
        result.Error.Should().BeNull();
        Http.Requests.Should().HaveCount(2);
        Recorder.Tokens.Should().ContainSingle();
    }

    [Test]
    public async Task GoIdIsAskedAboutWithTheCheapestCallThatNamesIt()
    {
        RespondToken();
        RespondGoIdKnown();

        await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        var request = Http.Requests[1];
        request.Method.Should().Be("GET");
        request.Uri.AbsoluteUri.Should().Be($"{ApiFixtures.TEST_URL}/eshops/{ApiFixtures.GO_ID}/events?max_items=1");
        request.Authorization.Should().Be($"Bearer {ApiFixtures.AccessToken}");
        Recorder.Records.Select(record => record.Path).Should().Equal("/oauth2/token", $"/eshops/{ApiFixtures.GO_ID}/events?max_items=1");
    }

    [TestCase(HttpStatusCode.NotFound, "error-404-goid", "8123456789", "HTTP 404, NOT_FOUND, Eshop not found: 8123456789")]
    [TestCase(HttpStatusCode.BadRequest, "error-400-goid", "abc", "HTTP 400, BAD_REQUEST, Eshop id must be a valid number")]
    [TestCase(HttpStatusCode.Forbidden, "error-403", "8123456789", "HTTP 403, FORBIDDEN, Operation not allowed, return_url must be HTTPS")]
    public async Task GoIdThatDoesNotBelongToTheCredentialsIsRejectedWithGoPaysAnswer(HttpStatusCode statusCode, string fixture, string goId, string goPayDetails)
    {
        RespondToken();
        Respond(statusCode, fixture);
        var credentials = ApiFixtures.Credentials(goId: goId);

        var result = await Client.CheckCredentialsAsync(credentials);

        result.Accepted.Should().BeFalse("payments cannot be created for this GoID");
        result.GoIdChecked.Should().BeTrue();
        result.GoIdRejected.Should().BeTrue();
        result.GrantedScopes.Should().Be(GoPayDefaults.Scopes, "GoPay knows the Client ID and the Client Secret");
        result.Error.CredentialsRejected.Should().BeFalse();
        result.Error.GoPayDetails.Should().Be(goPayDetails);
        Http.Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task WrongSecretIsNotAGoIdProblem()
    {
        Respond(HttpStatusCode.Unauthorized, "error-401");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.GoIdChecked.Should().BeFalse();
        result.GoIdRejected.Should().BeFalse();
    }

    [TestCase(HttpStatusCode.InternalServerError, "error-500")]
    [TestCase(HttpStatusCode.Unauthorized, "error-401-token")]
    public async Task FailureWhileAskingAboutTheGoIdIsNotAVerdictOnIt(HttpStatusCode statusCode, string fixture)
    {
        RespondToken();
        Respond(statusCode, fixture);

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeFalse("the check did not finish");
        result.GoIdChecked.Should().BeFalse();
        result.GoIdRejected.Should().BeFalse();
        result.Error.StatusCode.Should().Be((int)statusCode);
        Http.Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task GoPayOutOfReachWhileAskingAboutTheGoIdDoesNotThrow()
    {
        RespondToken();
        Http.Respond(_ => throw new HttpRequestException("Connection refused"));

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeFalse();
        result.GoIdRejected.Should().BeFalse();
        result.Error.NoAnswer.Should().BeTrue();
    }

    [Test]
    public async Task CheckAlwaysAsksGoPay()
    {
        RespondToken();
        RespondToken();
        RespondGoIdKnown();
        var credentials = ApiFixtures.Credentials();

        await Client.GetAccessTokenAsync(credentials);
        var result = await Client.CheckCredentialsAsync(credentials);

        result.Accepted.Should().BeTrue();
        Http.Requests.Should().HaveCount(3, "a held token says nothing about the credentials as they are now");
    }

    [Test]
    public async Task AcceptedTokenServesTheNextCalls()
    {
        RespondToken();
        RespondGoIdKnown();
        Respond(HttpStatusCode.OK, "payment-paid");
        var credentials = ApiFixtures.Credentials();

        await Client.CheckCredentialsAsync(credentials);
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        Http.Requests.Should().HaveCount(3);
    }

    [Test]
    public async Task WrongSecretIsRejectedWithGoPaysAnswer()
    {
        Respond(HttpStatusCode.Unauthorized, "error-401");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeFalse();
        result.GrantedScopes.Should().BeNull();
        result.MissingScopes.Should().BeEmpty();
        result.Error.CredentialsRejected.Should().BeTrue();
        result.Error.GoPayDetails.Should().Be("HTTP 401, UNAUTHORIZED, Invalid client_id or client_secret");
        Http.Requests.Should().HaveCount(1, "a 401 is about the Client ID and the Client Secret, the scopes are not tried one by one");
    }

    [Test]
    public async Task TokenWithFewerScopesTellsWhichAreMissing()
    {
        Respond(HttpStatusCode.OK, "token-two-scopes");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeTrue();
        result.GrantedScopes.Should().Be("payment:read payment:write");
        result.MissingScopes.Should().Equal("event:read", "shared:read");
        result.Error.Should().BeNull();
        result.GoIdChecked.Should().BeFalse("without the scope to read events GoPay cannot be asked about the GoID");
        Http.Requests.Should().HaveCount(1);
    }

    [Test]
    public async Task TokenThatDoesNotSayItsScopesReportsNothingMissing()
    {
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"opaque-token-without-claims\",\"expires_in\":900}");
        RespondGoIdKnown();

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeTrue();
        result.GrantedScopes.Should().BeNull();
        result.MissingScopes.Should().BeEmpty();
    }

    [TestCase(HttpStatusCode.BadRequest, "error-400-scope")]
    [TestCase(HttpStatusCode.Forbidden, "assumed-403-token-scope")]
    public async Task RefusedRequestIsRepeatedForEachScopeToFindTheMissingOne(HttpStatusCode refusal, string fixture)
    {
        Respond(refusal, fixture);
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-1\",\"scope\":\"payment:read\",\"expires_in\":900}");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-2\",\"scope\":\"payment:write\",\"expires_in\":900}");
        Respond(refusal, fixture);
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-4\",\"expires_in\":900}");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-5\",\"expires_in\":900}");
        var credentials = ApiFixtures.Credentials();

        var result = await Client.CheckCredentialsAsync(credentials);

        result.Accepted.Should().BeTrue("GoPay knows the Client ID and the Client Secret");
        result.GrantedScopes.Should().Be("payment:read payment:write shared:read");
        result.MissingScopes.Should().Equal("event:read");
        result.Error.Should().BeNull();
        Http.Requests.Select(request => request.Body).Should().Equal(
            "grant_type=client_credentials&scope=payment%3Aread%20payment%3Awrite%20event%3Aread%20shared%3Aread",
            "grant_type=client_credentials&scope=payment%3Aread",
            "grant_type=client_credentials&scope=payment%3Awrite",
            "grant_type=client_credentials&scope=event%3Aread",
            "grant_type=client_credentials&scope=shared%3Aread",
            "grant_type=client_credentials&scope=payment%3Aread%20payment%3Awrite%20shared%3Aread");
        TokenCache.Get(credentials).Token.Should().Be("token-5", "a token of one scope is of no use to the calls, one with all that is granted is");
        Recorder.Tokens.Should().ContainSingle();
        result.GoIdChecked.Should().BeFalse("the scope to read events is the missing one");
    }

    [Test]
    public async Task GoIdIsAskedAboutWithTheGrantedScopesWhenAnotherScopeIsRefused()
    {
        Respond(HttpStatusCode.BadRequest, "error-400-scope");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-1\",\"scope\":\"payment:read\",\"expires_in\":900}");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-2\",\"scope\":\"payment:write\",\"expires_in\":900}");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-3\",\"scope\":\"event:read\",\"expires_in\":900}");
        Respond(HttpStatusCode.BadRequest, "error-400-scope");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-5\",\"scope\":\"payment:read payment:write event:read\",\"expires_in\":900}");
        Respond(HttpStatusCode.NotFound, "error-404-goid");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        Http.Requests.Should().HaveCount(7);
        Http.Requests[6].Uri.AbsolutePath.Should().EndWith($"/eshops/{ApiFixtures.GO_ID}/events");
        Http.Requests[6].Authorization.Should().Be("Bearer token-5");
        result.MissingScopes.Should().Equal("shared:read");
        result.Accepted.Should().BeFalse();
        result.GoIdRejected.Should().BeTrue();
    }

    /// <summary>
    /// GoPay refuses the request for all the scopes and grants each of them on its own except "shared:read"
    /// </summary>
    private void RespondWithoutSharedRead()
    {
        Respond(HttpStatusCode.BadRequest, "error-400-scope");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-1\",\"scope\":\"payment:read\",\"expires_in\":900}");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-2\",\"scope\":\"payment:write\",\"expires_in\":900}");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-3\",\"scope\":\"event:read\",\"expires_in\":900}");
        Respond(HttpStatusCode.BadRequest, "error-400-scope");
    }

    private void RespondGrantedToken(string token)
    {
        Http.Respond(HttpStatusCode.OK, $"{{\"access_token\":\"{token}\",\"scope\":\"payment:read payment:write event:read\",\"expires_in\":900}}");
    }

    [Test]
    public async Task CredentialsAcceptedWithoutOneScopeServeTheCallsThatDoNotNeedIt()
    {
        RespondWithoutSharedRead();
        RespondGrantedToken("token-5");
        RespondGoIdKnown();
        Respond(HttpStatusCode.OK, "payment-paid");
        var credentials = ApiFixtures.Credentials();
        (await Client.CheckCredentialsAsync(credentials)).Accepted.Should().BeTrue();

        (await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID)).Id.Should().Be(ApiFixtures.PAYMENT_ID);

        Http.Requests.Last().Authorization.Should().Be("Bearer token-5");
        Http.Requests.Should().HaveCount(8, "the token of the check is good for the call");
    }

    [Test]
    public async Task ScopesThatAreGrantedAreLookedForOnce()
    {
        RespondWithoutSharedRead();
        RespondGrantedToken("token-5");
        Respond(HttpStatusCode.OK, "payment-paid");
        var credentials = ApiFixtures.Credentials();
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);
        Http.Requests.Should().HaveCount(7);

        //the token has run out
        Client.Now = Start.AddHours(1);
        RespondGrantedToken("token-6");
        Respond(HttpStatusCode.OK, "payment-paid");
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        Http.Requests.Should().HaveCount(9);
        Http.Requests[7].Body.Should().Be("grant_type=client_credentials&scope=payment%3Aread%20payment%3Awrite%20event%3Aread");
    }

    [Test]
    public async Task CheckAsksForAllTheScopesAgain()
    {
        //the missing one can have been granted since
        var credentials = ApiFixtures.Credentials();
        TokenCache.SetScopes(credentials, "payment:read payment:write event:read");
        RespondToken();
        RespondGoIdKnown();

        var result = await Client.CheckCredentialsAsync(credentials);

        result.MissingScopes.Should().BeEmpty();
        Http.Requests[0].Body.Should().EndWith("scope=payment%3Aread%20payment%3Awrite%20event%3Aread%20shared%3Aread");
        TokenCache.GetScopes(credentials).Should().BeNull();
    }

    [Test]
    public async Task ScopesThatAreNoLongerGrantedAreLookedForAgain()
    {
        var credentials = ApiFixtures.Credentials();
        TokenCache.SetScopes(credentials, "payment:read payment:write event:read shared:read");
        RespondWithoutSharedRead();
        RespondGrantedToken("token-5");
        Respond(HttpStatusCode.OK, "payment-paid");

        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        TokenCache.GetScopes(credentials).Should().Be("payment:read payment:write event:read");
    }

    [Test]
    public async Task RequestRefusedForEveryScopeIsNotAccepted()
    {
        for (var i = 0; i < 5; i++)
            Respond(HttpStatusCode.Forbidden, "assumed-403-token-scope");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeFalse();
        result.GrantedScopes.Should().BeNull();
        result.MissingScopes.Should().BeEmpty("nothing is known about single scopes when GoPay refuses everything");
        result.Error.StatusCode.Should().Be(403);
        result.Error.CredentialsRejected.Should().BeFalse();
        Http.Requests.Should().HaveCount(5);
    }

    [Test]
    public async Task FailureWhileAskingForSingleScopesIsNotAccepted()
    {
        Respond(HttpStatusCode.BadRequest, "error-400-scope");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-1\",\"scope\":\"payment:read\",\"expires_in\":900}");
        Respond(HttpStatusCode.InternalServerError, "error-500");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeFalse("the check did not finish");
        result.Error.StatusCode.Should().Be(500);
        result.MissingScopes.Should().BeEmpty();
        Http.Requests.Should().HaveCount(3);
    }

    [Test]
    public async Task GoPayOutOfReachIsNotAcceptedAndDoesNotThrow()
    {
        Http.Respond(_ => throw new HttpRequestException("Connection refused"));

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeFalse();
        result.Error.NoAnswer.Should().BeTrue();
        result.Error.CredentialsRejected.Should().BeFalse();
    }

    [Test]
    public async Task ErrorOfGoPaysSideIsNotAcceptedAndDoesNotThrow()
    {
        Respond(HttpStatusCode.InternalServerError, "error-500");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeFalse();
        result.Error.StatusCode.Should().Be(500);
        Http.Requests.Should().HaveCount(1);
    }

    [Test]
    public async Task IncompleteOrMissingCredentialsDoNotThrow()
    {
        var incomplete = await Client.CheckCredentialsAsync(new GoPayCredentials(false, ApiFixtures.GO_ID, ApiFixtures.CLIENT_ID, null));
        var missing = await Client.CheckCredentialsAsync(null);

        incomplete.Accepted.Should().BeFalse();
        incomplete.Error.Should().NotBeNull();
        missing.Accepted.Should().BeFalse();
        missing.Error.Should().NotBeNull();
        Http.Requests.Should().BeEmpty();
    }

    [Test]
    public async Task ScopeThatIsNotGrantedIsToldFromTheRequestedOnesWhateverIsAskedFor()
    {
        //a scope asked for on top that GoPay would leave out of the token (the sandbox grants card:read, so this is not recorded)
        Client.RequestedScopes = $"{GoPayDefaults.Scopes} card:read";
        RespondToken();
        RespondGoIdKnown();

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        Http.Requests[0].Body.Should().EndWith("shared%3Aread%20card%3Aread");
        result.Accepted.Should().BeTrue();
        result.MissingScopes.Should().Equal("card:read");
    }
}
