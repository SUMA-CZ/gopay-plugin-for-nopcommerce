using System.Net;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services.Api;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// The check of the credentials the configuration page makes (CFG-3): accepted or not, and which of the requested
/// scopes GoPay did not grant. GoPay does not document how it answers a scope that is not granted, so both possible
/// answers are covered: a token with fewer scopes, and a refusal of the whole request
/// </summary>
[TestFixture]
public class CredentialsCheckTests : GoPayClientTest
{
    [Test]
    public async Task AcceptedCredentialsWithAllScopes()
    {
        RespondToken();

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeTrue();
        result.GrantedScopes.Should().Be(GoPayDefaults.Scopes);
        result.MissingScopes.Should().BeEmpty();
        result.Error.Should().BeNull();
        Http.Requests.Should().HaveCount(1);
        Recorder.Tokens.Should().ContainSingle();
    }

    [Test]
    public async Task CheckAlwaysAsksGoPay()
    {
        RespondToken();
        RespondToken();
        var credentials = ApiFixtures.Credentials();

        await Client.GetAccessTokenAsync(credentials);
        var result = await Client.CheckCredentialsAsync(credentials);

        result.Accepted.Should().BeTrue();
        Http.Requests.Should().HaveCount(2, "a held token says nothing about the credentials as they are now");
    }

    [Test]
    public async Task AcceptedTokenServesTheNextCalls()
    {
        RespondToken();
        Respond(HttpStatusCode.OK, "payment-paid");
        var credentials = ApiFixtures.Credentials();

        await Client.CheckCredentialsAsync(credentials);
        await Client.GetPaymentAsync(credentials, ApiFixtures.PAYMENT_ID);

        Http.Requests.Should().HaveCount(2);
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
        result.Error.GoPayDetails.Should().Be("HTTP 401, UNAUTHORIZED, Invalid client credentials, client_secret does not match client_id");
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
    }

    [Test]
    public async Task TokenThatDoesNotSayItsScopesReportsNothingMissing()
    {
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"opaque-token-without-claims\",\"expires_in\":900}");

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        result.Accepted.Should().BeTrue();
        result.GrantedScopes.Should().BeNull();
        result.MissingScopes.Should().BeEmpty();
    }

    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.BadRequest)]
    public async Task RefusedRequestIsRepeatedForEachScopeToFindTheMissingOne(HttpStatusCode refusal)
    {
        Respond(refusal, "error-403-scope");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-1\",\"scope\":\"payment:read\",\"expires_in\":900}");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-2\",\"scope\":\"payment:write\",\"expires_in\":900}");
        Respond(refusal, "error-403-scope");
        Http.Respond(HttpStatusCode.OK, "{\"access_token\":\"token-4\",\"expires_in\":900}");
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
            "grant_type=client_credentials&scope=shared%3Aread");
        TokenCache.Get(credentials).Should().BeNull("a token of one scope is of no use to the calls");
        Recorder.Tokens.Should().BeEmpty();
    }

    [Test]
    public async Task RequestRefusedForEveryScopeIsNotAccepted()
    {
        for (var i = 0; i < 5; i++)
            Respond(HttpStatusCode.Forbidden, "error-403-scope");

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
        Respond(HttpStatusCode.Forbidden, "error-403-scope");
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
        //the experiment of the sandbox tests in small: card:read is asked for on top and GoPay leaves it out
        Client.RequestedScopes = $"{GoPayDefaults.Scopes} card:read";
        RespondToken();

        var result = await Client.CheckCredentialsAsync(ApiFixtures.Credentials());

        Http.Requests[0].Body.Should().EndWith("shared%3Aread%20card%3Aread");
        result.Accepted.Should().BeTrue();
        result.MissingScopes.Should().Equal("card:read");
    }
}
