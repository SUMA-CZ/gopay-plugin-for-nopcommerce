using System.Reflection;
using FluentMigrator;
using FluentMigrator.Infrastructure;
using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;
using Nop.Core;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Domain.Shipping;
using Nop.Core.Infrastructure;
using Nop.Data;
using Nop.Data.Migrations;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Configuration;
using Nop.Services.Customers;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Orders;
using Nop.Services.Plugins;
using Nop.Services.Stores;
using Nop.Tests;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// Base class of the tests that need nopCommerce: its real services on an in-memory SQLite database with the sample data
/// (see BaseNopTest of Nop.Tests), with the tables of the plugin created by the plugin's own migration.
/// Before each test the tables and the settings of the plugin are emptied and a fresh <see cref="Context"/> is made.
/// The database is shared by all tests of a run, so a test creates the orders it works with
/// </summary>
public abstract class GoPayTest : BaseNopTest
{
    private static readonly object _lock = new();
    private static bool _tablesCreated;

    /// <summary>
    /// Gets the builder of the plugin's classes for the running test
    /// </summary>
    protected GoPayTestContext Context { get; private set; }

    [OneTimeSetUp]
    public void GoPayOneTimeSetUp()
    {
        EnsurePluginTables();
    }

    [SetUp]
    public async Task GoPaySetUpAsync()
    {
        await ClearPluginDataAsync();
        await ResetCurrentCustomerAsync();
        EventRecorder.Reset();
        Context = new GoPayTestContext(ServiceProvider);
        RegisterPlugin();
    }

    /// <summary>
    /// Make the administrator the current customer again. The work context of the test container is one instance for the whole
    /// run and keeps the customer it was given last: the notification and the event-log task of the plugin set the built-in
    /// customer of background tasks, and a test that runs them with this work context would leave it to every later test
    /// </summary>
    private static async Task ResetCurrentCustomerAsync()
    {
        var workContext = GetService<IWorkContext>();
        var administrator = await GetService<ICustomerService>().GetCustomerByEmailAsync(NopTestsDefaults.AdminEmail);
        if ((await workContext.GetCurrentCustomerAsync())?.Id != administrator.Id)
            await workContext.SetCurrentCustomerAsync(administrator);
    }

    /// <summary>
    /// Make the plugin known to nopCommerce as an installed plugin, so that its own code can load it by system name
    /// (IPaymentPluginManager, IPaymentService, the checkout model factory, the e-mail tokens of an order).
    /// The instance nopCommerce gets is built by the <see cref="Context"/> of the running test.
    /// It is not active as a payment method or widget until a test adds it to PaymentSettings / WidgetSettings
    /// </summary>
    private void RegisterPlugin()
    {
        Singleton<IPluginsInfo>.Instance = new PluginsInfo(CommonHelper.DefaultFileProvider)
        {
            PluginDescriptors = new List<(PluginDescriptor, bool)>
            {
                (new GoPayTestPluginDescriptor
                {
                    PluginType = typeof(GoPayPaymentMethod),
                    SystemName = GoPayDefaults.SystemName,
                    FriendlyName = "Online payment",
                    Installed = true,
                    ReferencedAssembly = typeof(GoPayPaymentMethod).Assembly,
                    Factory = () => Context.Create<GoPayPaymentMethod>()
                }, true)
            }
        };
    }

    #region Plugin classes

    /// <summary>
    /// Get a class of the plugin (built by hand, see <see cref="GoPayTestContext"/>) or a service of nopCommerce
    /// </summary>
    protected T Get<T>()
    {
        return Context.Get<T>();
    }

    #endregion

    #region Tables and settings

    /// <summary>
    /// Create the tables of the plugin once per test run
    /// </summary>
    protected static void EnsurePluginTables()
    {
        lock (_lock)
        {
            if (_tablesCreated)
                return;

            ApplyPluginMigrationsUp();
            _tablesCreated = true;
        }
    }

    /// <summary>
    /// Run the migrations of the plugin the way an installation does: Installation and NoMatter migrations run, Update ones do not
    /// </summary>
    protected static void ApplyPluginMigrationsUp()
    {
        var migrationManager = GetService<IMigrationManager>();
        foreach (var migration in GetPluginMigrations().OrderBy(migration => migration.Version))
        {
            if (migration.Migration.GetType().GetCustomAttribute<NopMigrationAttribute>().TargetMigrationProcess != MigrationProcessType.Update)
                migrationManager.ApplyUpMigration(migration);
        }
    }

    /// <summary>
    /// Run Down of every migration of the plugin and forget that they were applied, the way an uninstall does
    /// </summary>
    protected static void ApplyPluginMigrationsDown()
    {
        var migrationManager = GetService<IMigrationManager>();
        foreach (var migration in GetPluginMigrations().OrderByDescending(migration => migration.Version))
            migrationManager.ApplyDownMigration(migration);
    }

    private static IList<IMigrationInfo> GetPluginMigrations()
    {
        //the test container scans only the migrations of Nop.Data, so the plugin's ones are handed to the runner one by one
        var conventions = GetService<IMigrationRunnerConventions>();
        var serviceProvider = GetService<IServiceProvider>();

        return typeof(GoPayDefaults).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IMigration).IsAssignableFrom(type) && type.GetCustomAttribute<NopMigrationAttribute>() is not null)
            .Select(type => conventions.GetMigrationInfoForMigration((IMigration)ActivatorUtilities.CreateInstance(serviceProvider, type)))
            .ToList();
    }

    /// <summary>
    /// Empty the tables of the plugin and delete its settings
    /// </summary>
    protected static async Task ClearPluginDataAsync()
    {
        EnsurePluginTables();

        await GetService<IRepository<GoPayPayment>>().TruncateAsync();
        await GetService<IRepository<GoPayClaim>>().TruncateAsync();
        await GetService<IRepository<GoPayEvent>>().TruncateAsync();
        await GetService<IRepository<GoPayAccountState>>().TruncateAsync();
        await GetService<IRepository<GoPayExchange>>().TruncateAsync();
        await GetService<IRepository<GoPayRefund>>().TruncateAsync();
        await GetService<IRepository<GoPayAlert>>().TruncateAsync();

        await GetService<ISettingService>().DeleteSettingAsync<GoPaySettings>();
    }

    /// <summary>
    /// Save the settings of the plugin, shared by all stores or for one store
    /// </summary>
    protected static async Task SaveSettingsAsync(GoPaySettings settings, int storeId = 0)
    {
        await GetService<ISettingService>().SaveSettingAsync(settings, storeId);
    }

    #endregion

    #region Orders

    /// <summary>
    /// Insert a new unpaid order (order status Pending, payment status Pending, nothing to ship) for the plugin's payment method.
    /// The customer is the administrator of the test shop, who is also the current customer of every test
    /// </summary>
    /// <param name="orderTotal">Order total in the primary store currency (USD)</param>
    /// <param name="customerCurrencyCode">Currency the customer shopped in</param>
    /// <param name="currencyRate">Rate of the customer's currency stored on the order</param>
    /// <param name="paymentMethodSystemName">Payment method; the plugin when null</param>
    /// <param name="customer">Customer; the administrator when null</param>
    /// <param name="storeId">Store; the first store when null</param>
    protected static async Task<Order> CreateOrderAsync(decimal orderTotal = 100M, string customerCurrencyCode = "USD", decimal currencyRate = 1M,
        string paymentMethodSystemName = null, Customer customer = null, int? storeId = null)
    {
        customer ??= await GetService<ICustomerService>().GetCustomerByEmailAsync(NopTestsDefaults.AdminEmail);
        storeId ??= (await GetService<IStoreService>().GetAllStoresAsync()).First().Id;
        var billingAddressId = customer.BillingAddressId ?? (await GetService<IRepository<Address>>().Table.FirstAsync()).Id;
        var language = (await GetService<ILanguageService>().GetAllLanguagesAsync()).First();

        var order = new Order
        {
            OrderGuid = Guid.NewGuid(),
            CustomOrderNumber = string.Empty,
            StoreId = storeId.Value,
            CustomerId = customer.Id,
            BillingAddressId = billingAddressId,
            CustomerLanguageId = language.Id,
            CustomerIp = NopTestsDefaults.HostIpAddress,
            OrderStatus = OrderStatus.Pending,
            PaymentStatus = PaymentStatus.Pending,
            ShippingStatus = ShippingStatus.ShippingNotRequired,
            PaymentMethodSystemName = paymentMethodSystemName ?? GoPayDefaults.SystemName,
            CustomerCurrencyCode = customerCurrencyCode,
            CurrencyRate = currencyRate,
            OrderSubtotalInclTax = orderTotal,
            OrderSubtotalExclTax = orderTotal,
            OrderTotal = orderTotal,
            CreatedOnUtc = DateTime.UtcNow
        };

        var orderService = GetService<IOrderService>();
        await orderService.InsertOrderAsync(order);
        order.CustomOrderNumber = order.Id.ToString();
        await orderService.UpdateOrderAsync(order);

        return order;
    }

    /// <summary>
    /// Read an order from the database, past every cache
    /// </summary>
    protected static async Task<Order> ReloadOrderAsync(int orderId)
    {
        return await GetService<IRepository<Order>>().Table.FirstOrDefaultAsync(order => order.Id == orderId);
    }

    /// <summary>
    /// Get the texts of the notes of an order, oldest first
    /// </summary>
    protected static async Task<IList<string>> GetOrderNotesAsync(int orderId)
    {
        return (await GetService<IOrderService>().GetOrderNotesByOrderIdAsync(orderId))
            .OrderBy(note => note.Id)
            .Select(note => note.Note)
            .ToList();
    }

    #endregion

    #region E-mails

    /// <summary>
    /// Switch a message template on or off; the "order paid" and "order refunded" templates are off after installation
    /// </summary>
    /// <param name="templateName">Template name, see MessageTemplateSystemNames</param>
    /// <param name="active">Whether the template is active</param>
    protected static async Task SetMessageTemplateActiveAsync(string templateName, bool active = true)
    {
        var messageTemplateService = GetService<IMessageTemplateService>();
        foreach (var template in await messageTemplateService.GetMessageTemplatesByNameAsync(templateName))
        {
            template.IsActive = active;
            await messageTemplateService.UpdateMessageTemplateAsync(template);
        }
    }

    /// <summary>
    /// Get the e-mails in the queue, newest first
    /// </summary>
    protected static async Task<IList<QueuedEmail>> GetQueuedEmailsAsync()
    {
        return await GetService<IQueuedEmailService>().SearchEmailsAsync(null, null, null, null, false, false, int.MaxValue, true);
    }

    #endregion
}
