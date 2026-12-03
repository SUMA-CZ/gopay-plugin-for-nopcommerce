using Nop.Core.Configuration;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay;

/// <summary>
/// Represents the plugin settings. They can be overridden per store, so the class is never injected:
/// load it for an explicit store with <see cref="Services.GoPaySettingsProvider"/>
/// </summary>
public class GoPaySettings : ISettings
{
    /// <summary>
    /// Gets or sets a value indicating whether the production environment is used; otherwise the test environment
    /// </summary>
    public bool UseProduction { get; set; }

    /// <summary>
    /// Gets or sets the GoID of the test environment
    /// </summary>
    public string TestGoId { get; set; }

    /// <summary>
    /// Gets or sets the Client ID of the test environment
    /// </summary>
    public string TestClientId { get; set; }

    /// <summary>
    /// Gets or sets the Client Secret of the test environment
    /// </summary>
    public string TestClientSecret { get; set; }

    /// <summary>
    /// Gets or sets the GoID of the production environment
    /// </summary>
    public string ProductionGoId { get; set; }

    /// <summary>
    /// Gets or sets the Client ID of the production environment
    /// </summary>
    public string ProductionClientId { get; set; }

    /// <summary>
    /// Gets or sets the Client Secret of the production environment
    /// </summary>
    public string ProductionClientSecret { get; set; }

    /// <summary>
    /// Gets or sets the codes of the accepted currencies; the plugin never charges in any other currency
    /// </summary>
    public List<string> AcceptedCurrencyCodes { get; set; } = new();

    /// <summary>
    /// Gets or sets what happens when the customer shops in a currency that is not accepted
    /// </summary>
    public UnacceptedCurrencyBehavior UnacceptedCurrencyBehavior { get; set; }

    /// <summary>
    /// Gets or sets the code of the fallback currency; one of the accepted currencies.
    /// Used only with <see cref="Domain.UnacceptedCurrencyBehavior.ChargeFallbackCurrency"/>
    /// </summary>
    public string FallbackCurrencyCode { get; set; }

    /// <summary>
    /// Gets or sets the additional fee
    /// </summary>
    public decimal AdditionalFee { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the additional fee is a percentage of the order total; otherwise a fixed amount
    /// </summary>
    public bool AdditionalFeePercentage { get; set; }

    /// <summary>
    /// Gets or sets the logo shown next to the payment option in checkout
    /// </summary>
    public GoPayLogo Logo { get; set; }

    /// <summary>
    /// Gets or sets the codes of the payment method logos shown in checkout under the payment option, see <see cref="GoPayPaymentMethodLogo"/>
    /// </summary>
    public List<string> PaymentMethodLogos { get; set; } = GoPayPaymentMethodLogo.Default.ToList();

    /// <summary>
    /// Gets or sets a value indicating whether alerts are sent by e-mail
    /// </summary>
    public bool AlertEmailEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets the address the alert e-mails go to; when empty, the address of the store's default e-mail account
    /// </summary>
    public string AlertEmailAddress { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether alerts are sent by SMS, through the SMS provider active in the shop
    /// </summary>
    public bool AlertSmsEnabled { get; set; }

    /// <summary>
    /// Gets or sets the phone number the alert SMS go to
    /// </summary>
    public string AlertSmsPhoneNumber { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the content of the requests to GoPay, of its answers
    /// and of the received notifications is recorded
    /// </summary>
    public bool DebugLog { get; set; }
}
