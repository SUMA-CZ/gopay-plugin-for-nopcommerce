using AwesomeAssertions;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Storage;

/// <summary>
/// "Paid exactly once": of any number of callers that claim one key, one gets it.
/// The test database (SQLite) has a single connection, so calls started together run one after another there.
/// The orders in which two requests can interleave are therefore played one by one with <see cref="InterleavedRepository{TEntity}"/>;
/// that the unique index holds under real parallel inserts is checked on PostgreSQL in the test environment
/// </summary>
[TestFixture]
public class ClaimServiceTests : GoPayTest
{
    private const int ORDER_ID = 7;

    private static readonly string _key = GoPayDefaults.GetPaidClaimKey(ORDER_ID);

    //ages of a claim on either side of the age at which it may be taken over
    private static readonly TimeSpan _stale = GoPayDefaults.StaleClaimAge + TimeSpan.FromMinutes(1);
    private static readonly TimeSpan _fresh = GoPayDefaults.StaleClaimAge - TimeSpan.FromMinutes(1);

    private static IRepository<GoPayClaim> Claims => GetService<IRepository<GoPayClaim>>();

    private static async Task<GoPayClaim> InsertClaimAsync(TimeSpan age, bool completed = false, string claimKey = null)
    {
        var claim = new GoPayClaim
        {
            ClaimKey = claimKey ?? _key,
            OrderId = ORDER_ID,
            CreatedOnUtc = DateTime.UtcNow - age,
            CompletedOnUtc = completed ? DateTime.UtcNow - age : null
        };
        await Claims.InsertAsync(claim, false);

        return claim;
    }

    #region Claiming

    [Test]
    public async Task FirstClaimOfAKeyWins()
    {
        (await Get<GoPayClaimService>().TryClaimAsync(_key, ORDER_ID)).Should().BeTrue();

        var claim = await Claims.Table.SingleAsync();
        claim.ClaimKey.Should().Be("paid:7");
        claim.OrderId.Should().Be(ORDER_ID);
        claim.CreatedOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        claim.CompletedOnUtc.Should().BeNull();
    }

    [Test]
    public async Task SecondClaimOfAKeyLoses()
    {
        var claimService = Get<GoPayClaimService>();

        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeTrue();
        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeFalse();
        (await new GoPayTestContext(ServiceProvider).Get<GoPayClaimService>().TryClaimAsync(_key, ORDER_ID)).Should().BeFalse("another request loses as well");

        (await Claims.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task ClaimsOfDifferentKeysDoNotAffectEachOther()
    {
        var claimService = Get<GoPayClaimService>();

        (await claimService.TryClaimAsync(GoPayDefaults.GetPaidClaimKey(1), 1)).Should().BeTrue();
        (await claimService.TryClaimAsync(GoPayDefaults.GetPaidClaimKey(2), 2)).Should().BeTrue();
        (await claimService.TryClaimAsync(GoPayDefaults.GetNoteClaimKey("300000001", GoPayDefaults.PaymentState.PAID), 1)).Should().BeTrue();
        (await claimService.TryClaimAsync(GoPayDefaults.GetNoteClaimKey("300000001", GoPayDefaults.PaymentState.CANCELED), 1)).Should().BeTrue();
        (await claimService.TryClaimAsync(GoPayDefaults.GetNoteClaimKey("300000001", GoPayDefaults.PaymentState.PAID), 1)).Should().BeFalse();

        (await Claims.Table.CountAsync()).Should().Be(4);
    }

    [Test]
    public async Task InsertRefusedByTheUniqueIndexLoses()
    {
        //both requests found no claim; the other one inserts first, so the insert of this one is refused by the database
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        var otherRequest = Get<GoPayClaimService>();
        var otherWon = false;
        repository.BeforeNextInsert(async () => otherWon = await otherRequest.TryClaimAsync(_key, ORDER_ID));

        (await new GoPayClaimService(repository.Object).TryClaimAsync(_key, ORDER_ID)).Should().BeFalse();

        otherWon.Should().BeTrue();
        repository.Inserts.Should().Be(1, "the claim was decided by the refused insert, not by the read before it");
        (await Claims.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task ManyRequestsThatAllFoundNoClaimHaveOneWinner()
    {
        //every request reads "no claim" and only then the next one starts; the last one inserts first.
        //All the others reach the database with an insert that the unique index refuses
        const int requests = 30;
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        var claimService = new GoPayClaimService(repository.Object);
        var results = new List<bool>();
        var started = 1;
        repository.BeforeInsert = async () =>
        {
            if (started++ < requests)
                results.Add(await claimService.TryClaimAsync(_key, ORDER_ID));
        };

        results.Add(await claimService.TryClaimAsync(_key, ORDER_ID));

        results.Should().HaveCount(requests);
        results.Count(won => won).Should().Be(1);
        repository.Inserts.Should().Be(requests);
        (await Claims.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task ManyClaimsStartedTogetherHaveOneWinner()
    {
        //not a proof of safety under parallel calls: the single connection of the test database serializes them
        var results = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => new GoPayTestContext(ServiceProvider).Get<GoPayClaimService>().TryClaimAsync(_key, ORDER_ID)));

        results.Count(won => won).Should().Be(1);
        (await Claims.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task InsertThatFailsForAnotherReasonIsRethrown()
    {
        var repository = new InterleavedRepository<GoPayClaim>(Claims)
        {
            BeforeInsert = () => throw new InvalidOperationException("the database is away")
        };

        await FluentActions.Awaiting(() => new GoPayClaimService(repository.Object).TryClaimAsync(_key, ORDER_ID))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("the database is away");

        (await Claims.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task ClaimNeedsAKey()
    {
        var claimService = Get<GoPayClaimService>();

        await FluentActions.Awaiting(() => claimService.TryClaimAsync(" ", ORDER_ID)).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => claimService.TryClaimAsync(null, ORDER_ID)).Should().ThrowAsync<ArgumentException>();
        (await claimService.GetAsync(null)).Should().BeNull();
        (await claimService.GetAsync("paid:404")).Should().BeNull();
    }

    [Test]
    public async Task ClaimIsReadFromTheDatabaseEveryTime()
    {
        var claimService = Get<GoPayClaimService>();
        await claimService.TryClaimAsync(_key, ORDER_ID);
        (await claimService.GetAsync(_key)).Should().NotBeNull();

        //a change made by another application instance
        var claim = await Claims.Table.SingleAsync();
        claim.CompletedOnUtc = DateTime.UtcNow;
        await Claims.UpdateAsync(claim, false);
        (await claimService.GetAsync(_key)).CompletedOnUtc.Should().NotBeNull();

        await Claims.DeleteAsync(stored => stored.ClaimKey == _key);
        (await claimService.GetAsync(_key)).Should().BeNull();
    }

    #endregion

    #region Completing

    [Test]
    public async Task CompletedClaimKeepsTheTimeOfItsFirstCompletion()
    {
        var claimService = Get<GoPayClaimService>();
        await claimService.TryClaimAsync(_key, ORDER_ID);

        await claimService.CompleteAsync(_key);
        var completedOnUtc = (await claimService.GetAsync(_key)).CompletedOnUtc;
        completedOnUtc.Should().NotBeNull();
        completedOnUtc.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        await Task.Delay(20);
        await claimService.CompleteAsync(_key);
        (await claimService.GetAsync(_key)).CompletedOnUtc.Should().Be(completedOnUtc);
    }

    [Test]
    public async Task CompletingAClaimNobodyHoldsDoesNothing()
    {
        await FluentActions.Awaiting(() => Get<GoPayClaimService>().CompleteAsync("paid:404")).Should().NotThrowAsync();

        (await Claims.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task ReleasedClaimCanBeHadByTheNextCaller()
    {
        var claimService = Get<GoPayClaimService>();
        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeTrue();

        await claimService.ReleaseAsync(await claimService.GetAsync(_key));

        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeTrue();
    }

    [Test]
    public async Task ClaimMadeAnewBySomebodyElseIsNotReleased()
    {
        //the owner took longer than the stale age; its claim was taken over
        var claimService = Get<GoPayClaimService>();
        var claim = await InsertClaimAsync(_stale);
        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeTrue();

        await claimService.ReleaseAsync(claim);

        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeFalse();
    }

    [Test]
    public async Task ReleasingNothingDoesNothing()
    {
        await FluentActions.Awaiting(() => Get<GoPayClaimService>().ReleaseAsync(null)).Should().NotThrowAsync();
    }

    [Test]
    public async Task CompletedClaimIsNeverTakenOver()
    {
        var claimService = Get<GoPayClaimService>();
        var completed = await InsertClaimAsync(TimeSpan.FromDays(30), completed: true);

        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeFalse();
        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeFalse();

        var stored = await Claims.Table.SingleAsync();
        stored.Id.Should().Be(completed.Id);
        stored.CompletedOnUtc.Should().NotBeNull();
    }

    [Test]
    public async Task ClaimCompletedLaterThanTheStaleAgeIsNotTakenOverAfterwards()
    {
        var claimService = Get<GoPayClaimService>();
        var claim = await InsertClaimAsync(_stale);

        await claimService.CompleteAsync(_key);

        (await claimService.TryClaimAsync(_key, ORDER_ID)).Should().BeFalse();
        (await Claims.Table.SingleAsync()).Id.Should().Be(claim.Id);
    }

    #endregion

    #region Taking over

    [Test]
    public async Task UncompletedClaimYoungerThanTheStaleAgeIsNotTakenOver()
    {
        var claim = await InsertClaimAsync(_fresh);

        (await Get<GoPayClaimService>().TryClaimAsync(_key, ORDER_ID)).Should().BeFalse();

        var stored = await Claims.Table.SingleAsync();
        stored.Id.Should().Be(claim.Id);
        stored.CompletedOnUtc.Should().BeNull();
    }

    [Test]
    public async Task StaleClaimIsTakenOverExactlyOnce()
    {
        var claimService = Get<GoPayClaimService>();
        var stale = await InsertClaimAsync(_stale);

        (await claimService.TryClaimAsync(_key, 8)).Should().BeTrue("the claim was left uncompleted for longer than the stale age");
        (await claimService.TryClaimAsync(_key, 9)).Should().BeFalse("the claim made anew is young");
        (await new GoPayTestContext(ServiceProvider).Get<GoPayClaimService>().TryClaimAsync(_key, 9)).Should().BeFalse();

        var stored = await Claims.Table.SingleAsync();
        stored.Id.Should().NotBe(stale.Id);
        stored.OrderId.Should().Be(8);
        stored.CreatedOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        stored.CompletedOnUtc.Should().BeNull();
    }

    [Test]
    public async Task StaleClaimIsTakenOverByOneOfManyStartedTogether()
    {
        //not a proof of safety under parallel calls: the single connection of the test database serializes them
        await InsertClaimAsync(_stale);

        var results = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => new GoPayTestContext(ServiceProvider).Get<GoPayClaimService>().TryClaimAsync(_key, ORDER_ID)));

        results.Count(won => won).Should().Be(1);
        (await Claims.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task TakeOverOfAnotherKeyLeavesTheStaleClaimAlone()
    {
        var stale = await InsertClaimAsync(_stale, claimKey: "paid:1");
        await InsertClaimAsync(_stale, claimKey: "paid:2");

        (await Get<GoPayClaimService>().TryClaimAsync("paid:2", 2)).Should().BeTrue();

        (await Claims.Table.SingleAsync(claim => claim.ClaimKey == "paid:1")).Id.Should().Be(stale.Id);
    }

    [Test]
    public async Task OfTwoRequestsThatBothFoundTheStaleClaimOneTakesItOver()
    {
        //both read the stale claim; the other request deletes it and claims anew before the delete of this one runs
        await InsertClaimAsync(_stale);
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        var otherRequest = Get<GoPayClaimService>();
        var otherWon = false;
        repository.BeforeNextDelete(async () => otherWon = await otherRequest.TryClaimAsync(_key, 8));

        (await new GoPayClaimService(repository.Object).TryClaimAsync(_key, 9)).Should().BeFalse("its delete removed nothing");

        otherWon.Should().BeTrue();
        repository.Inserts.Should().Be(0, "who did not remove the stale claim does not claim anew");
        (await Claims.Table.SingleAsync()).OrderId.Should().Be(8);
    }

    [Test]
    public async Task ManyRequestsThatAllFoundTheStaleClaimHaveOneWinner()
    {
        //every request reads the stale claim and only then the next one starts; the last one deletes first
        const int requests = 30;
        await InsertClaimAsync(_stale);
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        var claimService = new GoPayClaimService(repository.Object);
        var results = new List<bool>();
        var started = 1;
        repository.BeforeDelete = async () =>
        {
            if (started++ < requests)
                results.Add(await claimService.TryClaimAsync(_key, ORDER_ID));
        };

        results.Add(await claimService.TryClaimAsync(_key, ORDER_ID));

        results.Should().HaveCount(requests);
        results.Count(won => won).Should().Be(1);
        repository.Deletes.Should().Be(requests);
        repository.Inserts.Should().Be(1);
        (await Claims.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task RequestThatSlipsInBetweenTheDeleteAndTheNewClaimWinsAlone()
    {
        //this request removed the stale claim; before it claims anew, a request that finds no claim at all inserts its own
        await InsertClaimAsync(_stale);
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        var otherRequest = Get<GoPayClaimService>();
        var otherWon = false;
        repository.BeforeNextInsert(async () => otherWon = await otherRequest.TryClaimAsync(_key, 8));

        (await new GoPayClaimService(repository.Object).TryClaimAsync(_key, 9)).Should().BeFalse();

        otherWon.Should().BeTrue();
        repository.Deletes.Should().Be(1);
        (await Claims.Table.SingleAsync()).OrderId.Should().Be(8);
    }

    [Test]
    public async Task ClaimCompletedWhileItIsBeingTakenOverStays()
    {
        //the slow owner finishes between the read and the delete of the request that wants to take over
        var claim = await InsertClaimAsync(_stale);
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        var owner = Get<GoPayClaimService>();
        repository.BeforeNextDelete(() => owner.CompleteAsync(_key));

        (await new GoPayClaimService(repository.Object).TryClaimAsync(_key, 9)).Should().BeFalse();

        var stored = await Claims.Table.SingleAsync();
        stored.Id.Should().Be(claim.Id);
        stored.CompletedOnUtc.Should().NotBeNull();
        repository.Inserts.Should().Be(0);
    }

    [Test]
    public async Task DeleteRefusedBecauseAnotherRequestTookOverLoses()
    {
        //some databases refuse the second of two simultaneous deletes with an error instead of reporting no row
        await InsertClaimAsync(_stale);
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        var otherRequest = Get<GoPayClaimService>();
        repository.BeforeNextDelete(async () =>
        {
            await otherRequest.TryClaimAsync(_key, 8);
            throw new InvalidOperationException("could not serialize access due to concurrent update");
        });

        (await new GoPayClaimService(repository.Object).TryClaimAsync(_key, 9)).Should().BeFalse();

        repository.Inserts.Should().Be(0);
        (await Claims.Table.SingleAsync()).OrderId.Should().Be(8);
    }

    [Test]
    public async Task DeleteThatFailsForAnotherReasonIsRethrown()
    {
        var claim = await InsertClaimAsync(_stale);
        var repository = new InterleavedRepository<GoPayClaim>(Claims)
        {
            BeforeDelete = () => throw new InvalidOperationException("the database is away")
        };

        await FluentActions.Awaiting(() => new GoPayClaimService(repository.Object).TryClaimAsync(_key, 9))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("the database is away");

        (await Claims.Table.SingleAsync()).Id.Should().Be(claim.Id);
        repository.Inserts.Should().Be(0);
    }

    #endregion
}
