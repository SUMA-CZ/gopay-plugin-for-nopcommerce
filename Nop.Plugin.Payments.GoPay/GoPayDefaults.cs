using Nop.Core;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay;

/// <summary>
/// Represents the plugin constants
/// </summary>
public class GoPayDefaults
{
    #region Names

    /// <summary>
    /// Gets the plugin system name
    /// </summary>
    public static string SystemName => "Payments.GoPay";

    /// <summary>
    /// Gets the plugin version (the same as in plugin.json)
    /// </summary>
    public static string PluginVersion => typeof(GoPayDefaults).Assembly.GetName().Version?.ToString(3);

    /// <summary>
    /// Gets the user agent used to request GoPay
    /// </summary>
    public static string UserAgent => $"nopCommerce-{NopVersion.FULL_VERSION} {SystemName}-{PluginVersion}";

    /// <summary>
    /// Gets the prefix of the plugin locale resources
    /// </summary>
    public static string LocaleResourcePrefix => "Plugins.Payments.GoPay";

    /// <summary>
    /// Gets the prefix of the locale resources of the plugin enumerations
    /// </summary>
    public static string EnumLocaleResourcePrefix => "Enums.Nop.Plugin.Payments.GoPay";

    /// <summary>
    /// Gets the name of the locale resource nopCommerce reads the name of the payment option from, per language
    /// (see ILocalizationService.GetLocalizedFriendlyNameAsync); without it the name of plugin.json is shown
    /// </summary>
    public static string FriendlyNameLocaleResource => $"{NopLocalizationDefaults.PluginNameLocaleStringResourcesPrefix}{SystemName}";

    /// <summary>
    /// Gets the name of the setting that keeps the friendly name of plugin.json, which the merchant changes in the "Edit" window
    /// of the plugin or in the list of payment methods. An update replaces plugin.json; the plugin writes the name back
    /// </summary>
    public static string FriendlyNameSettingKey => "GoPay.FriendlyName";

    /// <summary>
    /// Gets the code of the language the Czech texts are installed for (compared with the unique SEO code of a language)
    /// </summary>
    public static string CzechLanguageCode => "cs";

    /// <summary>
    /// Gets the prefix of a system log entry that is an alert: "[GoPay] Alert [code]: ..." (documented behaviour, see <see cref="AlertCode"/>)
    /// </summary>
    public static string AlertPrefix => $"{LogPrefix} Alert";

    /// <summary>
    /// Gets the prefix of every system log entry of the plugin: "[GoPay] ..." (documented behaviour)
    /// </summary>
    public static string LogPrefix => "[GoPay]";

    /// <summary>
    /// Gets the path of the GoPay logo in the plugin directory
    /// </summary>
    public static string GoPayLogoPath => "Content/gopay-logo.svg";

    /// <summary>
    /// Gets the path of the neutral "card payment" logo in the plugin directory
    /// </summary>
    public static string NeutralLogoPath => "Content/neutral-logo.png";

    /// <summary>
    /// Gets the path of the styles of the admin pages
    /// </summary>
    public static string AdminStylesPath => "~/Plugins/Payments.GoPay/Content/admin.css";

    /// <summary>
    /// Gets the name of the attribute of an admin that keeps whether the "Advanced" part of the configuration page is folded away
    /// (nopCommerce's own script writes it when the admin folds or unfolds the part)
    /// </summary>
    public static string HideAdvancedBlockAttribute => "GoPayPage.HideAdvancedBlock";

    /// <summary>
    /// Gets the name of the attribute of an admin that keeps whether the GoPay block of the order page is folded away
    /// </summary>
    public static string HideOrderBlockAttribute => "GoPayOrderBlock.HideBlock";

    /// <summary>
    /// Gets the name of the text customers read as the description of the payment option
    /// </summary>
    public static string DescriptionLocaleResource => "Plugins.Payments.GoPay.PaymentMethodDescription";

    /// <summary>
    /// Gets the name of the message template the alert e-mails are made from
    /// </summary>
    public static string AlertMessageTemplateName => "GoPay.Alert";

    /// <summary>
    /// Gets the tokens of the alert message template
    /// </summary>
    public static (string Code, string Message, string Store, string Order, string PaymentId, string Details) AlertToken =>
        ("GoPay.AlertCode", "GoPay.AlertMessage", "GoPay.AlertStore", "GoPay.AlertOrder", "GoPay.AlertPaymentId", "GoPay.AlertDetails");

    #endregion

    #region GoPay

    /// <summary>
    /// Gets the GoPay Payments API address of the test and of the production environment
    /// </summary>
    public static (string Test, string Production) ServiceUrl => ("https://gw.sandbox.gopay.com/gp-gw/api/4.0/", "https://gate.gopay.com/gp-gw/api/4.0/");

    /// <summary>
    /// Gets the release of the GoPay documentation the plugin was checked against
    /// </summary>
    public static string DocumentationRelease => "5.2.0";

    /// <summary>
    /// Gets the article of GoPay's help on paying in the test environment; the test cards are taken from it
    /// </summary>
    public static string TestPaymentsHelpUrl => "https://help.gopay.com/en/articles/16847061-making-payments-in-the-test-environment";

    /// <summary>
    /// Gets the cards that pay in the test environment
    /// </summary>
    public static IReadOnlyList<(string Name, string Number)> TestCards => [("Mastercard", "5447 3800 0000 0006"), ("Visa", "4444 4444 4444 4448")];

    /// <summary>
    /// Gets the scopes requested with every access token (space-separated)
    /// </summary>
    public static string Scopes => $"{Scope.PAYMENT_READ} {Scope.PAYMENT_WRITE} {Scope.EVENT_READ} {Scope.SHARED_READ}";

    /// <summary>
    /// Gets the event types read from the event log (comma-separated)
    /// </summary>
    public static string EventTypes => "payments.*,refunds.*";

    /// <summary>
    /// Gets the type of nopCommerce's schedule task that cancels unpaid orders
    /// </summary>
    public static string AutoCancelTaskType => "Nop.Services.Orders.AutoCancelOrdersTask, Nop.Services";

    /// <summary>
    /// Gets the longest order number GoPay takes (documentation release 5.2.0, Payment Create Request). The order number
    /// of a payment is cut to it before it is sent, and what was sent is stored and later compared with GoPay's answer
    /// </summary>
    public static int OrderNumberLength => 128;

    /// <summary>
    /// Gets the currencies GoPay can charge
    /// </summary>
    public static IReadOnlyList<string> SupportedCurrencies => ["CZK", "EUR", "PLN", "USD", "GBP", "HUF", "RON"];

    /// <summary>
    /// Gets the path of the return address given to GoPay; appended to the URL of the order's store
    /// </summary>
    public static string ReturnPath => "Plugins/GoPay/Return";

    /// <summary>
    /// Gets the path of the address webhooks are received at; appended to the URL of the store. The merchant sends
    /// the address to GoPay, which sets webhooks up on request
    /// </summary>
    public static string WebhookPath => "Plugins/GoPay/Webhook";

    /// <summary>
    /// Gets the number of exchanges with GoPay the "Technical details" page shows
    /// </summary>
    public static int TechnicalDetailsExchanges => 50;

    /// <summary>
    /// Gets the name of the header a webhook carries its signature in
    /// </summary>
    public static string WebhookSignatureHeader => "X-GoPay-Signature";

    /// <summary>
    /// Gets the largest body of a webhook that is read, in bytes (an event carries identifiers only)
    /// </summary>
    public static int WebhookBodyLimit => 64 * 1024;

    /// <summary>
    /// Gets the shortest time between two requests for GoPay's signing keys of one account: a signature that names
    /// a key the plugin does not hold makes it ask again, and nobody should be able to make it ask without end
    /// </summary>
    public static TimeSpan WebhookKeyRefetchInterval => TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets the shortest time between two records of a refused webhook with one account: anybody can send a webhook,
    /// and nobody should be able to make the shop write to the account without end
    /// </summary>
    public static TimeSpan WebhookRefusalInterval => TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets the number of characters of a value nobody has vouched for (a part of a webhook whose signature was not checked)
    /// that are written to the system log and shown to the merchant
    /// </summary>
    public static int UnverifiedValueLength => 64;

    /// <summary>
    /// Gets the number of steps of the quick setup
    /// </summary>
    public static int QuickSetupSteps => 6;

    /// <summary>
    /// Gets the path of the notification address given to GoPay; appended to the URL of the order's store
    /// </summary>
    public static string NotificationPath => "Plugins/GoPay/Notification";

    #endregion

    #region Tunable numbers

    /// <summary>
    /// Gets the name, the type and the period (in seconds) of the schedule task that reads the event log.
    /// The merchant can retime the task in admin
    /// </summary>
    public static (string Name, string Type, int Period) EventLogTask =>
        ("Read event log (GoPay plugin)", "Nop.Plugin.Payments.GoPay.Services.EventLogTask", EventLogTaskPeriod);

    /// <summary>
    /// Gets the period (in seconds) the event log task is registered with
    /// </summary>
    public static int EventLogTaskPeriod => 300;

    /// <summary>
    /// Gets the overlap used when the event log is read: events are requested from the stored cursor minus this margin
    /// </summary>
    public static TimeSpan EventLogCursorMargin => TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets the time limit of every call to GoPay
    /// </summary>
    public static TimeSpan RequestTimeout => TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the time before its expiration at which the access token is renewed
    /// </summary>
    public static TimeSpan TokenRenewalMargin => TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets the age at which a claim that was not completed may be taken over by another caller
    /// </summary>
    public static TimeSpan StaleClaimAge => TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets the shortest time between two "order opened" status checks of one payment
    /// </summary>
    public static TimeSpan OrderOpenedCheckInterval => TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets the number of days a row of the exchange log is kept
    /// </summary>
    public static int ExchangeRetentionDays => 30;

    /// <summary>
    /// Gets the highest number of rows kept in the exchange log
    /// </summary>
    public static int ExchangeRetentionRows => 20000;

    /// <summary>
    /// Gets the number of days the request and response content is kept in the exchange log
    /// </summary>
    public static int ExchangeContentRetentionDays => 7;

    /// <summary>
    /// Gets the time within which the same alert is not raised again
    /// </summary>
    public static TimeSpan AlertRepeatInterval => TimeSpan.FromHours(24);

    /// <summary>
    /// Gets the number of failed payment creations within <see cref="CreateFailureWindow"/> that raises the alert "payments cannot be created"
    /// </summary>
    public static int CreateFailureCount => 3;

    /// <summary>
    /// Gets the time window in which failed payment creations are counted
    /// </summary>
    public static TimeSpan CreateFailureWindow => TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets the time without a successful read of the event log after which the alert "event log unreadable" is raised
    /// </summary>
    public static TimeSpan EventLogUnreadableAfter => TimeSpan.FromMinutes(60);

    /// <summary>
    /// Gets the number of decimals of the rate of a charge (units of the charged currency per unit of the order total).
    /// The rate is rounded to them before the amount is computed and the payment table keeps as many,
    /// so that the amount can be computed again from the stored rate
    /// </summary>
    public static int RateDecimals => 8;

    /// <summary>
    /// Gets the time after which GoPay expires a payment nobody tried to pay (GoPay's default)
    /// </summary>
    public static TimeSpan PaymentLifetime => TimeSpan.FromHours(1);

    /// <summary>
    /// Gets the time before its expiration from which an untouched payment is no longer continued and a new one is created:
    /// the customer needs time to pay
    /// </summary>
    public static TimeSpan PaymentReuseMargin => TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets the longest time a status check waits for another request that is marking the same order as paid
    /// </summary>
    public static TimeSpan ClaimWaitTime => TimeSpan.FromSeconds(3);

    /// <summary>
    /// Gets the time between two looks of a waiting status check at whether the other request has finished
    /// </summary>
    public static TimeSpan ClaimWaitStep => TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Gets the number of days GoPay keeps an event in its event log; nothing older is asked for
    /// </summary>
    public static int EventRetentionDays => 30;

    /// <summary>
    /// Gets the number of events asked for in one page of the event log (the highest GoPay allows)
    /// </summary>
    public static int EventPageSize => 100;

    /// <summary>
    /// Gets the number of pages of the event log after which one read gives up
    /// </summary>
    public static int EventPageLimit => 1000;

    /// <summary>
    /// Gets the time after its receipt at which a stored event is given up (marked as processed, with one log entry) when the
    /// status check of its payment cannot succeed by repeating it: GoPay does not know the payment, or the credentials
    /// the payment was created with are no longer stored
    /// </summary>
    public static TimeSpan UnprocessableEventAge => TimeSpan.FromHours(24);

    /// <summary>
    /// Gets the number of rows of the exchange log loaded and saved at once when old content is removed
    /// </summary>
    public static int ExchangeContentPruneBatchSize => 500;

    /// <summary>
    /// Gets the time after a check of the credentials with GoPay within which the checklist does not ask GoPay again
    /// (the configuration page is shown right after its credentials were saved and checked)
    /// </summary>
    public static TimeSpan CredentialsCheckFreshness => TimeSpan.FromSeconds(30);

    /// <summary>
    /// Gets the time after a status check of a payment within which starting another payment of its order does not ask GoPay again
    /// (paying again has asked right before)
    /// </summary>
    public static TimeSpan PaymentCheckFreshness => TimeSpan.FromSeconds(10);

    /// <summary>
    /// Gets the number of periods of the event log task, and the shortest period (in seconds) taken for it, after which
    /// the checklist says that its last successful run is too old
    /// </summary>
    public static (int Periods, int ShortestPeriod) EventLogTaskOverdue => (3, 60);

    /// <summary>
    /// Gets the time after which redacting a content is given up; such a content is not recorded at all
    /// </summary>
    public static TimeSpan RedactionTimeout => TimeSpan.FromSeconds(2);

    /// <summary>
    /// Gets the number of days the checklist looks back for alerts and refused webhooks
    /// </summary>
    public static int ChecklistAlertDays => 7;

    /// <summary>
    /// Gets the longest time GoPay waits for a bank transfer
    /// </summary>
    public static TimeSpan BankTransferWait => TimeSpan.FromDays(7);

    /// <summary>
    /// Gets the age up to which a payment whose result is not known stands in the way of another payment of its order:
    /// the longest time GoPay waits and a margin
    /// </summary>
    public static TimeSpan PaymentUnderWayLimit => BankTransferWait + TimeSpan.FromDays(1);

    #endregion

    #region Claim keys

    /// <summary>
    /// Gets the key of the claim "this order is marked as paid"
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>Claim key</returns>
    public static string GetPaidClaimKey(int orderId)
    {
        return $"paid:{orderId}";
    }

    /// <summary>
    /// Gets the key of the claim "the order note about this state of this payment is written"
    /// </summary>
    /// <param name="goPayPaymentId">GoPay payment identifier</param>
    /// <param name="state">GoPay payment state</param>
    /// <returns>Claim key</returns>
    public static string GetNoteClaimKey(string goPayPaymentId, string state)
    {
        return $"note:{goPayPaymentId}:{state}";
    }

    /// <summary>
    /// Gets the key of the claim "this refund is booked on the order"
    /// </summary>
    /// <param name="goPayRefundId">GoPay refund identifier</param>
    /// <returns>Claim key</returns>
    public static string GetRefundClaimKey(string goPayRefundId)
    {
        return $"refund:{goPayRefundId}";
    }

    /// <summary>
    /// Gets the key of the claim "the failure of this refund is recorded on the order"
    /// </summary>
    /// <param name="goPayRefundId">GoPay refund identifier</param>
    /// <returns>Claim key</returns>
    public static string GetRefundFailedClaimKey(string goPayRefundId)
    {
        return $"refund-failed:{goPayRefundId}";
    }

    /// <summary>
    /// Gets the key of the claim "a refund of this order is being requested". It is held only while one request asks GoPay,
    /// so that two requests at the same moment (a double click) do not both find the same rest and both send a refund
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>Claim key</returns>
    public static string GetRefundRequestClaimKey(int orderId)
    {
        return $"refund-request:{orderId}";
    }

    /// <summary>
    /// Gets the key of the claim "refunds are being booked on this order". It is held only while one request books,
    /// so that two refunds of one order are never added to the refunded amount at the same moment
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>Claim key</returns>
    public static string GetRefundBookingClaimKey(int orderId)
    {
        return $"refund-booking:{orderId}";
    }

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents the route names
    /// </summary>
    public class Route
    {
        /// <summary>
        /// Gets the configuration route name
        /// </summary>
        public static string Configuration => "Plugin.Payments.GoPay.Configure";

        /// <summary>
        /// Gets the name of the route the customer returns to from the gateway
        /// </summary>
        public static string Return => "Plugin.Payments.GoPay.Return";

        /// <summary>
        /// Gets the name of the route GoPay's notification is sent to
        /// </summary>
        public static string Notification => "Plugin.Payments.GoPay.Notification";

        /// <summary>
        /// Gets the name of the route GoPay's webhooks are sent to
        /// </summary>
        public static string Webhook => "Plugin.Payments.GoPay.Webhook";

        /// <summary>
        /// Gets the name of the route of the "payment failed" page of an order whose payment could not be created
        /// </summary>
        public static string PaymentFailed => "Plugin.Payments.GoPay.PaymentFailed";

        /// <summary>
        /// Gets the name of the route of the quick setup
        /// </summary>
        public static string QuickSetup => "Plugin.Payments.GoPay.QuickSetup";

        /// <summary>
        /// Gets the name of the route of the "Technical details" page
        /// </summary>
        public static string TechnicalDetails => "Plugin.Payments.GoPay.TechnicalDetails";

        /// <summary>
        /// Gets the name of the route of the button "Check status with GoPay now" of the admin order page
        /// </summary>
        public static string CheckStatus => "Plugin.Payments.GoPay.CheckStatus";

        /// <summary>
        /// Gets the name of the route that starts paying an order again
        /// </summary>
        public static string PayAgain => "Plugin.Payments.GoPay.PayAgain";
    }

    /// <summary>
    /// Represents the scopes of GoPay's access token
    /// </summary>
    public class Scope
    {
        /// <summary>
        /// Reading payments and refunds
        /// </summary>
        public const string PAYMENT_READ = "payment:read";

        /// <summary>
        /// Creating, cancelling and refunding payments
        /// </summary>
        public const string PAYMENT_WRITE = "payment:write";

        /// <summary>
        /// Reading the event log
        /// </summary>
        public const string EVENT_READ = "event:read";

        /// <summary>
        /// Reading the keys webhooks are signed with
        /// </summary>
        public const string SHARED_READ = "shared:read";
    }

    /// <summary>
    /// Represents the addresses of the admin pages the checklist sends the merchant to, relative to the application
    /// </summary>
    public class AdminPath
    {
        /// <summary>
        /// Gets the configuration page of the plugin
        /// </summary>
        public static string Configuration => "~/Admin/GoPay/Configure";

        /// <summary>
        /// Gets the parts of the configuration page the checklist leads to
        /// </summary>
        public static (string Connection, string Currencies, string Alerts) ConfigurationPart =>
            ($"{Configuration}#gopay-connection", $"{Configuration}#gopay-currencies", $"{Configuration}#gopay-alerts");

        /// <summary>
        /// Gets the list of payment methods
        /// </summary>
        public static string PaymentMethods => "~/Admin/Payment/Methods";

        /// <summary>
        /// Gets the country restrictions of payment methods
        /// </summary>
        public static string PaymentRestrictions => "~/Admin/Payment/MethodRestrictions";

        /// <summary>
        /// Gets the list of plugins, where a plugin is limited to stores and customer roles
        /// </summary>
        public static string Plugins => "~/Admin/Plugin/List";

        /// <summary>
        /// Gets the catalog settings, where access control is switched on
        /// </summary>
        public static string CatalogSettings => "~/Admin/Setting/Catalog";

        /// <summary>
        /// Gets the order settings, where the auto-cancel of unpaid orders is set
        /// </summary>
        public static string OrderSettings => "~/Admin/Setting/Order";

        /// <summary>
        /// Gets the setting that lets customers pay an order again
        /// </summary>
        public static string RePostSetting => "~/Admin/Setting/AllSettings?settingName=AllowRePostingPayments";

        /// <summary>
        /// Gets the list of currencies
        /// </summary>
        public static string Currencies => "~/Admin/Currency/List";

        /// <summary>
        /// Gets the list of stores
        /// </summary>
        public static string Stores => "~/Admin/Store/List";

        /// <summary>
        /// Gets the list of schedule tasks
        /// </summary>
        public static string ScheduleTasks => "~/Admin/ScheduleTask/List";

        /// <summary>
        /// Gets the system log
        /// </summary>
        public static string Log => "~/Admin/Log/List";

        /// <summary>
        /// Gets the list of message templates
        /// </summary>
        public static string MessageTemplates => "~/Admin/MessageTemplate/List";

        /// <summary>
        /// Gets the list of languages, from where the texts of a language are edited
        /// </summary>
        public static string Languages => "~/Admin/Language/List";

        /// <summary>
        /// Gets the list of SMS providers
        /// </summary>
        public static string SmsProviders => "~/Admin/Sms/Providers";
    }

    /// <summary>
    /// Represents the alert codes. An alert is one system log entry
    /// "[GoPay] Alert [code]: sentence Store: ... Order: ... GoPay payment: ... GoPay: ...".
    /// The prefix, the codes and the log levels are documented behaviour and do not change without a changelog entry
    /// </summary>
    public class AlertCode
    {
        /// <summary>
        /// Credentials were rejected by GoPay (log level: Error)
        /// </summary>
        public const string CREDENTIALS_REJECTED = "credentials-rejected";

        /// <summary>
        /// Payments cannot be created (log level: Error)
        /// </summary>
        public const string PAYMENT_CREATE_FAILING = "payment-create-failing";

        /// <summary>
        /// GoPay refused a payment because of its currency (log level: Error)
        /// </summary>
        public const string CURRENCY_REFUSED = "currency-refused";

        /// <summary>
        /// The payment GoPay reports does not match its order (log level: Error)
        /// </summary>
        public const string PAYMENT_MISMATCH = "payment-mismatch";

        /// <summary>
        /// Money was received for a cancelled order (log level: Error)
        /// </summary>
        public const string PAID_ORDER_CANCELLED = "paid-order-cancelled";

        /// <summary>
        /// A second payment was received for an order that is already paid (log level: Error)
        /// </summary>
        public const string SECOND_PAYMENT = "second-payment";

        /// <summary>
        /// A requested refund failed (log level: Error)
        /// </summary>
        public const string REFUND_FAILED = "refund-failed";

        /// <summary>
        /// The event log could not be read for a longer time (log level: Warning)
        /// </summary>
        public const string EVENT_LOG_UNREADABLE = "event-log-unreadable";

        /// <summary>
        /// Gets the codes whose cause is a state of the shop or of the GoPay account, not one order or payment:
        /// such an alert is not raised again for every customer who meets the same cause
        /// </summary>
        public static IReadOnlyList<string> CauseCodes => [CREDENTIALS_REJECTED, PAYMENT_CREATE_FAILING, CURRENCY_REFUSED, EVENT_LOG_UNREADABLE];

        /// <summary>
        /// Gets the codes logged as a warning; every other code is logged as an error
        /// </summary>
        public static IReadOnlyList<string> WarningCodes => [EVENT_LOG_UNREADABLE];
    }

    /// <summary>
    /// Represents the GoPay payment states the plugin knows. States are kept as the strings GoPay sent;
    /// a value that is not listed here passes through every layer unchanged
    /// </summary>
    public class PaymentState
    {
        /// <summary>
        /// The payment exists, nobody tried to pay it yet
        /// </summary>
        public const string CREATED = "CREATED";

        /// <summary>
        /// An attempt to pay is under way and its result is not known yet
        /// </summary>
        public const string PAYMENT_METHOD_CHOSEN = "PAYMENT_METHOD_CHOSEN";

        /// <summary>
        /// The payment was paid
        /// </summary>
        public const string PAID = "PAID";

        /// <summary>
        /// The customer gave up, the payment was declined or the merchant cancelled it
        /// </summary>
        public const string CANCELED = "CANCELED";

        /// <summary>
        /// The payment expired
        /// </summary>
        public const string TIMEOUTED = "TIMEOUTED";

        /// <summary>
        /// Part of the payment was refunded
        /// </summary>
        public const string PARTIALLY_REFUNDED = "PARTIALLY_REFUNDED";

        /// <summary>
        /// The payment was fully refunded
        /// </summary>
        public const string REFUNDED = "REFUNDED";

        /// <summary>
        /// Pre-authorisation, not used by the plugin
        /// </summary>
        public const string AUTHORIZED = "AUTHORIZED";

        /// <summary>
        /// Gets the states in which a payment can no longer become paid
        /// </summary>
        public static IReadOnlyList<string> Closed => [PAID, CANCELED, TIMEOUTED, PARTIALLY_REFUNDED, REFUNDED];
    }

    /// <summary>
    /// Represents the GoPay refund states the plugin knows. States are kept as the strings GoPay sent
    /// </summary>
    public class RefundState
    {
        /// <summary>
        /// GoPay accepted the refund and is processing it
        /// </summary>
        public const string REQUESTED = "REQUESTED";

        /// <summary>
        /// The refund was settled
        /// </summary>
        public const string SUCCESS = "SUCCESS";

        /// <summary>
        /// The refund could not be processed
        /// </summary>
        public const string FAILED = "FAILED";
    }

    /// <summary>
    /// Represents the GoPay event types the plugin knows. Types are kept as the strings GoPay sent;
    /// an event of a type that is not listed here is stored and asks for nothing
    /// </summary>
    public class EventType
    {
        /// <summary>
        /// A payment was paid
        /// </summary>
        public const string PAYMENTS_PAID = "payments.paid";

        /// <summary>
        /// A payment was cancelled or declined
        /// </summary>
        public const string PAYMENTS_CANCELED = "payments.canceled";

        /// <summary>
        /// A payment expired
        /// </summary>
        public const string PAYMENTS_TIMEOUTED = "payments.timeouted";

        /// <summary>
        /// A refund was carried out
        /// </summary>
        public const string REFUNDS_SUCCEEDED = "refunds.succeeded";

        /// <summary>
        /// A refund failed
        /// </summary>
        public const string REFUNDS_FAILED = "refunds.failed";

        /// <summary>
        /// Gets the event types that lead to a status check of their payment
        /// </summary>
        public static IReadOnlyList<string> Checked => [PAYMENTS_PAID, PAYMENTS_CANCELED, PAYMENTS_TIMEOUTED, REFUNDS_SUCCEEDED, REFUNDS_FAILED];
    }

    /// <summary>
    /// Represents the lengths of the bounded text columns of the plugin tables. The table builders create the columns with them
    /// and the services cut or refuse longer values with them, because some databases refuse a row with a longer value
    /// </summary>
    public class ColumnLength
    {
        /// <summary>
        /// Gets the length of a GoPay payment identifier
        /// </summary>
        public static int GoPayPaymentId => 100;

        /// <summary>
        /// Gets the length of a GoPay refund identifier
        /// </summary>
        public static int GoPayRefundId => 100;

        /// <summary>
        /// Gets the length of a GoID
        /// </summary>
        public static int GoId => 50;

        /// <summary>
        /// Gets the length of the key of an account (environment and GoID)
        /// </summary>
        public static int AccountKey => 100;

        /// <summary>
        /// Gets the length of a claim key
        /// </summary>
        public static int ClaimKey => 200;

        /// <summary>
        /// Gets the length of a currency code
        /// </summary>
        public static int CurrencyCode => 10;

        /// <summary>
        /// Gets the length of the order number sent to GoPay
        /// </summary>
        public static int OrderNumber => OrderNumberLength;

        /// <summary>
        /// Gets the length of a GoPay payment state
        /// </summary>
        public static int State => 50;

        /// <summary>
        /// Gets the length of the name of the payment instrument GoPay reports
        /// </summary>
        public static int PaymentInstrument => 100;

        /// <summary>
        /// Gets the length of a GoPay event identifier
        /// </summary>
        public static int EventId => 100;

        /// <summary>
        /// Gets the length of a GoPay event type
        /// </summary>
        public static int EventType => 100;

        /// <summary>
        /// Gets the length of the key of the cause of an alert
        /// </summary>
        public static int AlertKey => 200;

        /// <summary>
        /// Gets the length of an alert code
        /// </summary>
        public static int AlertCode => 50;

        /// <summary>
        /// Gets the length of an HTTP method
        /// </summary>
        public static int HttpMethod => 10;
    }

    /// <summary>
    /// Represents the sources of a signal that leads to the status check
    /// </summary>
    public class SignalSource
    {
        /// <summary>
        /// The customer returned from the gateway
        /// </summary>
        public const string RETURN = "return";

        /// <summary>
        /// GoPay's notification
        /// </summary>
        public const string NOTIFICATION = "notification";

        /// <summary>
        /// An event read from the event log
        /// </summary>
        public const string EVENT_LOG = "event-log";

        /// <summary>
        /// A webhook
        /// </summary>
        public const string WEBHOOK = "webhook";

        /// <summary>
        /// The customer or the merchant opened the order
        /// </summary>
        public const string ORDER_OPENED = "order-opened";

        /// <summary>
        /// The order was cancelled and its untouched payment could not be cancelled at GoPay
        /// </summary>
        public const string ORDER_CANCELLED = "order-cancelled";

        /// <summary>
        /// The button "Check status with GoPay now" in admin
        /// </summary>
        public const string ADMIN = "admin";

        /// <summary>
        /// The customer wants to pay again
        /// </summary>
        public const string PAY_AGAIN = "pay-again";
    }

    #endregion
}
