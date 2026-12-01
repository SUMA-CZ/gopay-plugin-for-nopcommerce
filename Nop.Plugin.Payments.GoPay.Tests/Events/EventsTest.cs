using Moq;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Events;

/// <summary>
/// Base class of the tests of the notification and of the event log: the status check is a stub that remembers
/// which payments it was asked about and answers with the outcome the test sets
/// </summary>
public abstract class EventsTest : GoPayTest
{
    protected const string GO_ID = "8123456789";
    protected const string OTHER_GO_ID = "8111111111";
    protected const string PRODUCTION_GO_ID = "8987654321";
    protected const string PAYMENT_ID = "300000001";
    protected const int FIRST_STORE_ID = 1;
    protected const int SECOND_STORE_ID = 2;

    /// <summary>
    /// Gets the stub of the status check
    /// </summary>
    protected Mock<GoPaySynchronizer> Synchronizer { get; private set; }

    /// <summary>
    /// Gets the status checks asked for, oldest first
    /// </summary>
    protected List<(string GoPayPaymentId, string Source)> StatusChecks { get; private set; }

    /// <summary>
    /// Gets the outcomes of the status check by GoPay payment identifier; a payment that is not here is synchronized
    /// </summary>
    protected Dictionary<string, GoPaySyncOutcome> Outcomes { get; private set; }

    /// <summary>
    /// Gets the reasons why the status check did not end as synchronized, by GoPay payment identifier
    /// </summary>
    protected Dictionary<string, GoPaySyncFailure> Failures { get; private set; }

    [SetUp]
    public void SetUpStatusCheck()
    {
        StatusChecks = new List<(string, string)>();
        Outcomes = new Dictionary<string, GoPaySyncOutcome>();
        Failures = new Dictionary<string, GoPaySyncFailure>();

        Synchronizer = Context.Mock<GoPaySynchronizer>();
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Returns((string goPayPaymentId, string source) =>
            {
                StatusChecks.Add((goPayPaymentId, source));

                return Task.FromResult(new GoPaySyncResult
                {
                    Outcome = Outcomes.GetValueOrDefault(goPayPaymentId, GoPaySyncOutcome.Synchronized),
                    Failure = Failures.GetValueOrDefault(goPayPaymentId, GoPaySyncFailure.None),
                    Message = Failures.TryGetValue(goPayPaymentId, out var failure) ? $"The check of {goPayPaymentId} ended with {failure}." : null
                });
            });
    }

    /// <summary>
    /// Let the status check of a payment end as not made, for the passed reason
    /// </summary>
    protected void CannotBeChecked(string goPayPaymentId, GoPaySyncFailure failure)
    {
        Outcomes[goPayPaymentId] = GoPaySyncOutcome.NotChecked;
        Failures[goPayPaymentId] = failure;
    }

    /// <summary>
    /// Settings with the credentials of the test and, when its GoID is passed, of the production environment
    /// </summary>
    protected static GoPaySettings NewSettings(string testGoId = GO_ID, string productionGoId = null, bool useProduction = false, bool debugLog = false)
    {
        return new GoPaySettings
        {
            UseProduction = useProduction,
            TestGoId = testGoId,
            TestClientId = testGoId is null ? null : "client",
            TestClientSecret = testGoId is null ? null : $"secret of {testGoId}",
            ProductionGoId = productionGoId,
            ProductionClientId = productionGoId is null ? null : "client",
            ProductionClientSecret = productionGoId is null ? null : $"secret of {productionGoId}",
            DebugLog = debugLog
        };
    }

    /// <summary>
    /// Insert the record of a payment; no order is needed, the status check is a stub
    /// </summary>
    protected async Task<GoPayPayment> InsertPaymentAsync(string goPayPaymentId = PAYMENT_ID, string state = GoPayDefaults.PaymentState.CREATED,
        bool isProduction = false, string goId = GO_ID, int storeId = FIRST_STORE_ID, DateTime? createdOnUtc = null)
    {
        var payment = new GoPayPayment
        {
            OrderId = 1000,
            StoreId = storeId,
            GoPayPaymentId = goPayPaymentId,
            IsProduction = isProduction,
            GoId = goId,
            AmountInMinorUnits = 10000,
            CurrencyCode = "CZK",
            Rate = 1,
            OrderNumber = "1000",
            State = state,
            CreatedOnUtc = createdOnUtc ?? DateTime.UtcNow
        };
        await Get<GoPayPaymentRecordService>().InsertAsync(payment);

        return payment;
    }

    /// <summary>
    /// Get what the plugin knows about an account
    /// </summary>
    protected async Task<GoPayAccountState> GetAccountStateAsync(string goId = GO_ID, bool isProduction = false)
    {
        return await Get<GoPayAccountStateService>().GetAsync(isProduction, goId);
    }
}
