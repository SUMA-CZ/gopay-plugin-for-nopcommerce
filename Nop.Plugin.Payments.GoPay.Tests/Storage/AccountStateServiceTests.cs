using AwesomeAssertions;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Storage;

/// <summary>
/// One row per environment and GoID, created on first use, also when two requests create it at the same moment
/// </summary>
[TestFixture]
public class AccountStateServiceTests : GoPayTest
{
    private const string GO_ID = "8123456789";

    private static IRepository<GoPayAccountState> AccountStates => GetService<IRepository<GoPayAccountState>>();

    [Test]
    public async Task NothingIsKnownAboutAnAccountThatWasNeverUsed()
    {
        var accountStateService = Get<GoPayAccountStateService>();

        (await accountStateService.GetAsync(false, GO_ID)).Should().BeNull();
        (await accountStateService.GetAsync(false, null)).Should().BeNull();
        (await accountStateService.GetAsync(false, " ")).Should().BeNull();
        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeFalse();
        (await AccountStates.Table.CountAsync()).Should().Be(0, "reading creates nothing");
    }

    [Test]
    public async Task FirstChangeCreatesTheRowAndLaterChangesKeepWhatOthersWrote()
    {
        var accountStateService = Get<GoPayAccountStateService>();
        var cursor = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        var returned = await accountStateService.UpdateAsync(false, GO_ID, accountState => accountState.EventLogCursorUtc = cursor);
        returned.Id.Should().BePositive();
        returned.EventLogCursorUtc.Should().Be(cursor);

        await accountStateService.UpdateAsync(false, GO_ID, accountState => accountState.EventsProcessed += 3);
        await new GoPayTestContext(ServiceProvider).Get<GoPayAccountStateService>()
            .UpdateAsync(false, GO_ID, accountState => accountState.LastNotificationOnUtc = cursor.AddHours(1));
        await accountStateService.UpdateAsync(false, GO_ID, accountState => accountState.EventsProcessed += 2);

        var stored = await AccountStates.Table.SingleAsync();
        stored.AccountKey.Should().Be("test:8123456789");
        stored.IsProduction.Should().BeFalse();
        stored.GoId.Should().Be(GO_ID);
        stored.EventLogCursorUtc.Should().Be(cursor);
        stored.EventsProcessed.Should().Be(5);
        stored.LastNotificationOnUtc.Should().Be(cursor.AddHours(1));
        stored.CredentialsAccepted.Should().BeFalse();

        var read = await accountStateService.GetAsync(false, GO_ID);
        read.Id.Should().Be(stored.Id);
        read.EventsProcessed.Should().Be(5);
    }

    [Test]
    public async Task TestAndProductionAccountOfOneGoIdAreSeparate()
    {
        var accountStateService = Get<GoPayAccountStateService>();

        await accountStateService.SetCredentialsAcceptedAsync(false, GO_ID, "payment:read");
        await accountStateService.SetCredentialsRejectedAsync(true, GO_ID, "HTTP 401");
        await accountStateService.UpdateAsync(false, "8999999999", accountState => accountState.EventsProcessed = 1);

        (await AccountStates.Table.CountAsync()).Should().Be(3);
        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();
        (await accountStateService.AreCredentialsAcceptedAsync(true, GO_ID)).Should().BeFalse();
        (await accountStateService.GetAsync(true, GO_ID)).AccountKey.Should().Be("production:8123456789");
        (await accountStateService.GetAsync(true, GO_ID)).IsProduction.Should().BeTrue();
    }

    [Test]
    public async Task GoIdWithSpacesAroundIsTheSameAccount()
    {
        var accountStateService = Get<GoPayAccountStateService>();

        await accountStateService.UpdateAsync(false, $" {GO_ID} ", accountState => accountState.EventsProcessed = 1);
        await accountStateService.UpdateAsync(false, GO_ID, accountState => accountState.EventsProcessed += 1);

        var stored = await AccountStates.Table.SingleAsync();
        stored.GoId.Should().Be(GO_ID);
        stored.EventsProcessed.Should().Be(2);
        (await accountStateService.GetAsync(false, $"{GO_ID} ")).Should().NotBeNull();
    }

    [Test]
    public async Task ChangeCannotMoveTheRowToAnotherAccount()
    {
        var accountStateService = Get<GoPayAccountStateService>();

        await accountStateService.UpdateAsync(false, GO_ID, accountState =>
        {
            accountState.AccountKey = "production:1";
            accountState.IsProduction = true;
            accountState.GoId = "1";
            accountState.EventsProcessed = 4;
        });

        var stored = await AccountStates.Table.SingleAsync();
        stored.AccountKey.Should().Be("test:8123456789");
        stored.IsProduction.Should().BeFalse();
        stored.GoId.Should().Be(GO_ID);
        stored.EventsProcessed.Should().Be(4);
    }

    [Test]
    public async Task ChangeNeedsAnAccount()
    {
        var accountStateService = Get<GoPayAccountStateService>();

        await FluentActions.Awaiting(() => accountStateService.UpdateAsync(false, " ", _ => { })).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => accountStateService.UpdateAsync(false, GO_ID, null)).Should().ThrowAsync<ArgumentNullException>();
        (await AccountStates.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task RowIsCreatedOnceWhenManyChangesStartTogether()
    {
        //not a proof of safety under parallel calls: the single connection of the test database serializes them
        await Task.WhenAll(Enumerable.Range(0, 30)
            .Select(_ => new GoPayTestContext(ServiceProvider).Get<GoPayAccountStateService>()
                .UpdateAsync(false, GO_ID, accountState => accountState.EventsProcessed++)));

        var stored = await AccountStates.Table.SingleAsync();
        stored.EventsProcessed.Should().Be(30);
    }

    [Test]
    public async Task RowCreatedByAnotherRequestMeanwhileIsUsed()
    {
        //both requests found no row; the other one inserts first, so the insert of this one is refused by the unique index
        var repository = new InterleavedRepository<GoPayAccountState>(AccountStates);
        var otherRequest = Get<GoPayAccountStateService>();
        repository.BeforeNextInsert(() => otherRequest.SetCredentialsAcceptedAsync(false, GO_ID, "payment:read"));

        var returned = await new GoPayAccountStateService(repository.Object)
            .UpdateAsync(false, GO_ID, accountState => accountState.EventsProcessed = 6);

        var stored = await AccountStates.Table.SingleAsync();
        returned.Id.Should().Be(stored.Id);
        stored.EventsProcessed.Should().Be(6, "the change of this request was applied to the row of the other request");
        stored.CredentialsAccepted.Should().BeTrue("what the other request wrote was read before the change");
        stored.GrantedScopes.Should().Be("payment:read");
        repository.Inserts.Should().Be(1);
    }

    [Test]
    public async Task ManyRequestsThatAllFoundNoRowCreateOne()
    {
        //every request reads "no row" and only then the next one starts; the last one inserts first
        const int requests = 20;
        var repository = new InterleavedRepository<GoPayAccountState>(AccountStates);
        var accountStateService = new GoPayAccountStateService(repository.Object);
        var started = 1;
        repository.BeforeInsert = async () =>
        {
            if (started++ < requests)
                await accountStateService.UpdateAsync(false, GO_ID, accountState => accountState.EventsProcessed++);
        };

        await accountStateService.UpdateAsync(false, GO_ID, accountState => accountState.EventsProcessed++);

        repository.Inserts.Should().Be(requests);
        (await AccountStates.Table.SingleAsync()).EventsProcessed.Should().Be(requests);
    }

    [Test]
    public async Task InsertThatFailsForAnotherReasonIsRethrown()
    {
        var repository = new InterleavedRepository<GoPayAccountState>(AccountStates)
        {
            BeforeInsert = () => throw new InvalidOperationException("the database is away")
        };

        await FluentActions.Awaiting(() => new GoPayAccountStateService(repository.Object).UpdateAsync(false, GO_ID, _ => { }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("the database is away");

        (await AccountStates.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task AcceptedAndRejectedCredentialsAreRecorded()
    {
        var accountStateService = Get<GoPayAccountStateService>();

        await accountStateService.SetCredentialsAcceptedAsync(false, GO_ID, "payment:read payment:write");
        var accepted = await accountStateService.GetAsync(false, GO_ID);
        accepted.CredentialsAccepted.Should().BeTrue();
        accepted.CredentialsCheckedOnUtc.Should().NotBeNull();
        accepted.CredentialsCheckedOnUtc.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        accepted.CredentialsError.Should().BeNull();
        accepted.GrantedScopes.Should().Be("payment:read payment:write");
        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();

        await accountStateService.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401, UNAUTHORIZED");
        var rejected = await accountStateService.GetAsync(false, GO_ID);
        rejected.CredentialsAccepted.Should().BeFalse();
        rejected.CredentialsError.Should().Be("HTTP 401, UNAUTHORIZED");
        rejected.GrantedScopes.Should().Be("payment:read payment:write", "the scopes granted earlier are left as they are");
        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeFalse();

        await accountStateService.SetCredentialsAcceptedAsync(false, GO_ID, "payment:read");
        var acceptedAgain = await accountStateService.GetAsync(false, GO_ID);
        acceptedAgain.CredentialsAccepted.Should().BeTrue();
        acceptedAgain.CredentialsError.Should().BeNull();
        acceptedAgain.GrantedScopes.Should().Be("payment:read");
        (await AccountStates.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task RejectionIsNewsOnceUntilTheCredentialsAreAcceptedAgain()
    {
        var accountStateService = Get<GoPayAccountStateService>();
        (await accountStateService.AreCredentialsRejectedAsync(false, GO_ID)).Should().BeFalse("nothing is known about the account");

        //never checked before: news
        (await accountStateService.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401")).Should().BeTrue();
        (await accountStateService.AreCredentialsRejectedAsync(false, GO_ID)).Should().BeTrue();

        //whoever notices it next (another request, the schedule task) is told that it is known already
        (await new GoPayTestContext(ServiceProvider).Get<GoPayAccountStateService>().SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401, again")).Should().BeFalse();
        (await accountStateService.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401, once more")).Should().BeFalse();
        (await accountStateService.GetAsync(false, GO_ID)).CredentialsError.Should().Be("HTTP 401, once more", "the last answer of GoPay is kept");

        //the other environment of the same GoID is another account
        (await accountStateService.AreCredentialsRejectedAsync(true, GO_ID)).Should().BeFalse();
        (await accountStateService.SetCredentialsRejectedAsync(true, GO_ID, "HTTP 401")).Should().BeTrue();

        //accepted again (the configuration page was saved), then rejected: news again
        await accountStateService.SetCredentialsAcceptedAsync(false, GO_ID, "payment:read");
        (await accountStateService.AreCredentialsRejectedAsync(false, GO_ID)).Should().BeFalse();
        (await accountStateService.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401")).Should().BeTrue();
        (await accountStateService.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401")).Should().BeFalse();
    }

    [Test]
    public async Task AccountThatWasOnlyUsedIsNeitherAcceptedNorRejected()
    {
        //a row made by another writer (the time of a notification, the cursor of the event log) says nothing about the credentials
        var accountStateService = Get<GoPayAccountStateService>();
        await accountStateService.UpdateAsync(false, GO_ID, accountState => accountState.LastNotificationOnUtc = DateTime.UtcNow);

        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeFalse();
        (await accountStateService.AreCredentialsRejectedAsync(false, GO_ID)).Should().BeFalse();
        (await accountStateService.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401")).Should().BeTrue();
    }

    [Test]
    public async Task AccountStateIsReadFromTheDatabaseEveryTime()
    {
        var accountStateService = Get<GoPayAccountStateService>();
        await accountStateService.SetCredentialsAcceptedAsync(false, GO_ID, "payment:read");
        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();

        //a change made by another application instance
        var stored = await AccountStates.Table.SingleAsync();
        stored.CredentialsAccepted = false;
        await AccountStates.UpdateAsync(stored, false);

        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeFalse();
    }

    [Test]
    public void NoSecretAndNoTokenHasAColumn()
    {
        //of a token only its times are kept
        var properties = typeof(GoPayAccountState).GetProperties();

        properties.Should().NotContain(property => property.Name.Contains("Secret", StringComparison.OrdinalIgnoreCase));
        properties.Where(property => property.Name.Contains("Token", StringComparison.OrdinalIgnoreCase))
            .Should().OnlyContain(property => property.PropertyType == typeof(DateTime?));
    }

    [Test]
    public async Task CredentialsNobodyCouldAskGoPayAboutAreNeitherAcceptedNorRejected()
    {
        var accountStateService = Get<GoPayAccountStateService>();
        await accountStateService.SetCredentialsAcceptedAsync(false, "8123456789", GoPayDefaults.Scopes);

        await accountStateService.SetCredentialsNotCheckedAsync(false, "8123456789", "GoPay did not answer");

        (await accountStateService.AreCredentialsAcceptedAsync(false, "8123456789")).Should().BeFalse("the payment option is not offered with them");
        (await accountStateService.AreCredentialsRejectedAsync(false, "8123456789")).Should().BeFalse("the event-log task still reads the account");
        (await accountStateService.GetAsync(false, "8123456789")).CredentialsError.Should().Be("GoPay did not answer");

        //a rejection after that is news
        (await accountStateService.SetCredentialsRejectedAsync(false, "8123456789", "HTTP 401")).Should().BeTrue();
    }
}
