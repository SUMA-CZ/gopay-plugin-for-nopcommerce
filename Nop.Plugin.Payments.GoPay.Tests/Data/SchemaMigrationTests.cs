using AwesomeAssertions;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Data;

/// <summary>
/// The tables of the plugin, created by its own migration on the test database (SQLite)
/// </summary>
[TestFixture]
public class SchemaMigrationTests : GoPayTest
{
    private static GoPayPayment NewPayment(string goPayPaymentId)
    {
        return new GoPayPayment
        {
            OrderId = 1,
            StoreId = 1,
            GoPayPaymentId = goPayPaymentId,
            GoId = "8123456789",
            AmountInMinorUnits = 10000,
            CurrencyCode = "CZK",
            Rate = 1.23456789M,
            OrderNumber = "1",
            State = GoPayDefaults.PaymentState.CREATED,
            CreatedOnUtc = DateTime.UtcNow
        };
    }

    private static GoPayClaim NewClaim(string claimKey)
    {
        return new GoPayClaim { ClaimKey = claimKey, OrderId = 1, CreatedOnUtc = DateTime.UtcNow };
    }

    private static GoPayEvent NewEvent(string eventId)
    {
        return new GoPayEvent
        {
            EventId = eventId,
            Type = "payments.paid",
            OccurredOnUtc = DateTime.UtcNow,
            GoPayPaymentId = "300000001",
            Source = GoPayEventSource.Webhook,
            GoId = "8123456789",
            ReceivedOnUtc = DateTime.UtcNow
        };
    }

    private static GoPayAccountState NewAccountState(string goId)
    {
        return new GoPayAccountState { AccountKey = GoPayCredentials.GetAccountKey(false, goId), GoId = goId };
    }

    private static async Task<IList<string>> GetUniqueIndexSqlAsync(string tableName)
    {
        return (await GetService<INopDataProvider>()
            .QueryAsync<string>($"SELECT sql FROM sqlite_master WHERE type = 'index' AND tbl_name = '{tableName}' AND sql LIKE '%UNIQUE%'"))
            .ToList();
    }

    [Test]
    public async Task AllFiveTablesExistAndStoreRows()
    {
        await GetService<IRepository<GoPayPayment>>().InsertAsync(NewPayment("300000001"));
        await GetService<IRepository<GoPayClaim>>().InsertAsync(NewClaim(GoPayDefaults.GetPaidClaimKey(1)));
        await GetService<IRepository<GoPayEvent>>().InsertAsync(NewEvent("01ARZ3NDEKTSV4RRFFQ69G5FAV"));
        await GetService<IRepository<GoPayAccountState>>().InsertAsync(NewAccountState("8123456789"));
        await GetService<IRepository<GoPayExchange>>().InsertAsync(new GoPayExchange
        {
            CreatedOnUtc = DateTime.UtcNow,
            Direction = GoPayExchangeDirection.Notification,
            Method = "GET",
            Path = "/Plugins/GoPay/Notification?id=300000001",
            StatusCode = 200
        });

        var payment = await GetService<IRepository<GoPayPayment>>().Table.SingleAsync();
        payment.GoPayPaymentId.Should().Be("300000001");
        payment.AmountInMinorUnits.Should().Be(10000);
        payment.Rate.Should().Be(1.23456789M, "the rate keeps eight decimals");
        payment.LastCheckedOnUtc.Should().BeNull();

        (await GetService<IRepository<GoPayClaim>>().Table.SingleAsync()).CompletedOnUtc.Should().BeNull();
        (await GetService<IRepository<GoPayEvent>>().Table.SingleAsync()).Source.Should().Be(GoPayEventSource.Webhook);
        (await GetService<IRepository<GoPayAccountState>>().Table.SingleAsync()).AccountKey.Should().Be("test:8123456789");
        (await GetService<IRepository<GoPayExchange>>().Table.SingleAsync()).Direction.Should().Be(GoPayExchangeDirection.Notification);
    }

    [Test]
    public async Task UniqueIndexesExist()
    {
        (await GetUniqueIndexSqlAsync(nameof(GoPayPayment))).Should().ContainSingle(sql => sql.Contains(nameof(GoPayPayment.GoPayPaymentId)));
        (await GetUniqueIndexSqlAsync(nameof(GoPayClaim))).Should().ContainSingle(sql => sql.Contains(nameof(GoPayClaim.ClaimKey)));
        (await GetUniqueIndexSqlAsync(nameof(GoPayEvent))).Should().ContainSingle(sql => sql.Contains(nameof(GoPayEvent.EventId)));
        (await GetUniqueIndexSqlAsync(nameof(GoPayAccountState))).Should().ContainSingle(sql => sql.Contains(nameof(GoPayAccountState.AccountKey)));
        (await GetUniqueIndexSqlAsync(nameof(GoPayRefund))).Should().ContainSingle(sql => sql.Contains(nameof(GoPayRefund.GoPayRefundId)));
        (await GetUniqueIndexSqlAsync(nameof(GoPayAlert))).Should().ContainSingle(sql => sql.Contains(nameof(GoPayAlert.AlertKey)));
    }

    [Test]
    public async Task TablesAddedAfterTheFirstVersionExistAndStoreRows()
    {
        await GetService<IRepository<GoPayRefund>>().InsertAsync(new GoPayRefund
        {
            GoPayRefundId = "3050000001",
            PaymentRecordId = 1,
            GoPayPaymentId = "300000001",
            OrderId = 1,
            AmountInMinorUnits = 2500,
            CurrencyCode = "CZK",
            OrderAmount = 12.3456M,
            State = GoPayDefaults.RefundState.REQUESTED,
            Origin = GoPayRefundOrigin.GoPayAccount,
            CreatedOnUtc = DateTime.UtcNow
        });
        await GetService<IRepository<GoPayAlert>>().InsertAsync(new GoPayAlert
        {
            AlertKey = "second-payment:1:300000001",
            AlertCode = GoPayDefaults.AlertCode.SECOND_PAYMENT,
            Message = new string('m', 5000),
            LastOccurredOnUtc = DateTime.UtcNow
        });

        var refund = await GetService<IRepository<GoPayRefund>>().Table.SingleAsync();
        refund.OrderAmount.Should().Be(12.3456M);
        refund.Origin.Should().Be(GoPayRefundOrigin.GoPayAccount);
        refund.BookedOnUtc.Should().BeNull();
        (await GetService<IRepository<GoPayAlert>>().Table.SingleAsync()).Message.Should().HaveLength(5000);
    }

    [Test]
    public void EveryTableOfAnUpdateIsAlsoCreatedByTheInstallation()
    {
        //on a reinstall nopCommerce does not run Update migrations, so the installation migration has to create every table
        var migrationsFolder = Path.Combine(PluginSource.Directory, "Data");
        var installation = File.ReadAllText(Path.Combine(migrationsFolder, "SchemaMigration.cs"));
        var created = Directory.GetFiles(migrationsFolder, "*Migration.cs")
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"CreateTableIfNotExists<(\w+)>").Select(match => match.Groups[1].Value))
            .Distinct()
            .ToList();

        created.Should().HaveCountGreaterThan(5);
        created.Should().OnlyContain(table => installation.Contains($"CreateTableIfNotExists<{table}>"));
    }

    [Test]
    public async Task SecondRowWithTheSameUniqueValueIsRefused()
    {
        var payments = GetService<IRepository<GoPayPayment>>();
        await payments.InsertAsync(NewPayment("300000001"));
        await FluentActions.Awaiting(() => payments.InsertAsync(NewPayment("300000001"))).Should().ThrowAsync<Exception>();
        (await payments.Table.CountAsync()).Should().Be(1);

        var claims = GetService<IRepository<GoPayClaim>>();
        await claims.InsertAsync(NewClaim("paid:1"));
        await FluentActions.Awaiting(() => claims.InsertAsync(NewClaim("paid:1"))).Should().ThrowAsync<Exception>();
        await claims.InsertAsync(NewClaim("paid:2"));
        (await claims.Table.CountAsync()).Should().Be(2);

        var events = GetService<IRepository<GoPayEvent>>();
        await events.InsertAsync(NewEvent("01ARZ3NDEKTSV4RRFFQ69G5FAV"));
        await FluentActions.Awaiting(() => events.InsertAsync(NewEvent("01ARZ3NDEKTSV4RRFFQ69G5FAV"))).Should().ThrowAsync<Exception>();
        (await events.Table.CountAsync()).Should().Be(1);

        var accountStates = GetService<IRepository<GoPayAccountState>>();
        await accountStates.InsertAsync(NewAccountState("8123456789"));
        await FluentActions.Awaiting(() => accountStates.InsertAsync(NewAccountState("8123456789"))).Should().ThrowAsync<Exception>();
        (await accountStates.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task UninstallKeepsTheTablesAndReinstallFindsTheRows()
    {
        await GetService<IRepository<GoPayPayment>>().InsertAsync(NewPayment("300000001"));
        await GetService<IRepository<GoPayClaim>>().InsertAsync(NewClaim("paid:1"));

        try
        {
            //what nopCommerce does on uninstall: Down of every migration, the version rows are deleted
            ApplyPluginMigrationsDown();

            (await GetService<IRepository<GoPayPayment>>().Table.CountAsync()).Should().Be(1, "the tables are kept on uninstall");
        }
        finally
        {
            //what nopCommerce does on install: the Installation migration runs again
            ApplyPluginMigrationsUp();
        }

        (await GetService<IRepository<GoPayPayment>>().Table.SingleAsync()).GoPayPaymentId.Should().Be("300000001");
        (await GetService<IRepository<GoPayClaim>>().Table.SingleAsync()).ClaimKey.Should().Be("paid:1");
        (await GetUniqueIndexSqlAsync(nameof(GoPayClaim))).Should().ContainSingle();
    }
}
