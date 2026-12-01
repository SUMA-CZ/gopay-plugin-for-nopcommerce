using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// The access tokens held in memory
/// </summary>
[TestFixture]
public class TokenCacheTests
{
    private static AccessToken Token(string value = "token")
    {
        return new AccessToken { Token = value, ExpiresIn = 900, ObtainedOnUtc = DateTime.UtcNow };
    }

    [Test]
    public void TokenIsHeldPerEnvironmentAndClientId()
    {
        var cache = new GoPayTokenCache();
        var token = Token();

        cache.Set(ApiFixtures.Credentials(), token);

        cache.Get(ApiFixtures.Credentials()).Should().BeSameAs(token);
        cache.Get(ApiFixtures.Credentials(goId: "8999999999")).Should().BeSameAs(token);
        cache.Get(ApiFixtures.Credentials(clientId: $" {ApiFixtures.CLIENT_ID} ")).Should().BeSameAs(token);
        cache.Get(ApiFixtures.Credentials(isProduction: true)).Should().BeNull();
        cache.Get(ApiFixtures.Credentials(clientId: "1999999999")).Should().BeNull();
    }

    [Test]
    public void TokenObtainedWithAnotherSecretIsNotHandedOut()
    {
        var cache = new GoPayTokenCache();

        cache.Set(ApiFixtures.Credentials(), Token());

        cache.Get(ApiFixtures.Credentials(clientSecret: "cs_00000000000000000000000000000000")).Should().BeNull();
        cache.Get(ApiFixtures.Credentials()).Should().NotBeNull();
    }

    [Test]
    public void TokenIsReplacedAndForgotten()
    {
        var cache = new GoPayTokenCache();
        var credentials = ApiFixtures.Credentials();
        var newer = Token("newer");

        cache.Set(credentials, Token());
        cache.Set(credentials, newer);
        cache.Get(credentials).Should().BeSameAs(newer);

        cache.Remove(credentials);
        cache.Get(credentials).Should().BeNull();

        cache.Set(credentials, newer);
        cache.Set(credentials, null);
        cache.Get(credentials).Should().BeNull();
        cache.Invoking(tokens => tokens.Remove(credentials)).Should().NotThrow();
    }

    [Test]
    public void CachesDoNotShareTokens()
    {
        var cache = new GoPayTokenCache();

        cache.Set(ApiFixtures.Credentials(), Token());

        new GoPayTokenCache().Get(ApiFixtures.Credentials()).Should().BeNull("nothing is kept in static fields");
    }

    [Test]
    public async Task RightToRequestATokenIsGivenToOneCallerAtATime()
    {
        var cache = new GoPayTokenCache();
        var credentials = ApiFixtures.Credentials();

        var first = await cache.LockAsync(credentials, TimeSpan.FromSeconds(5));
        var second = await cache.LockAsync(credentials, TimeSpan.FromMilliseconds(50));
        var other = await cache.LockAsync(ApiFixtures.Credentials(isProduction: true), TimeSpan.FromMilliseconds(50));

        first.Should().NotBeNull();
        second.Should().BeNull("the wait is limited: a caller then goes on without the right");
        other.Should().NotBeNull("other credentials do not wait");

        first.Dispose();
        first.Dispose();
        using var third = await cache.LockAsync(credentials, TimeSpan.FromMilliseconds(50));
        third.Should().NotBeNull();
        (await cache.LockAsync(credentials, TimeSpan.FromMilliseconds(50))).Should().BeNull("giving the right back twice does not free it twice");
    }
}
