using Microsoft.AspNetCore.Mvc.Rendering;
using Nop.Web.Framework.Models;
using Nop.Web.Framework.Mvc.ModelBinding;

namespace Nop.Plugin.Payments.GoPay.Models.Admin;

/// <summary>
/// Represents the configuration model. The Client Secret properties only receive what the merchant typed:
/// a stored Client Secret is never put into the model
/// </summary>
public record ConfigurationModel : BaseNopModel
{
    #region Ctor

    public ConfigurationModel()
    {
        AcceptedCurrencyCodes = new List<string>();
        AvailableCurrencies = new List<SelectListItem>();
        AvailableLogos = new List<SelectListItem>();
        AvailableFallbackCurrencies = new List<SelectListItem>();
        AvailableUnacceptedCurrencyBehaviors = new List<SelectListItem>();
    }

    #endregion

    #region Properties

    public int ActiveStoreScopeConfiguration { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the credentials of the environment in use are filled in
    /// </summary>
    public bool IsConfigured { get; set; }

    /// <summary>
    /// Gets or sets the checklist; null when the page shows a configuration that was not saved
    /// </summary>
    public ChecklistModel Checklist { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.UseProduction")]
    public bool UseProduction { get; set; }
    public bool UseProduction_OverrideForStore { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the test environment is active according to the stored settings
    /// </summary>
    public bool TestEnvironmentActive { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.GoId")]
    public string TestGoId { get; set; }
    public bool TestGoId_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.ClientId")]
    public string TestClientId { get; set; }
    public bool TestClientId_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.ClientSecret")]
    public string TestClientSecret { get; set; }
    public bool TestClientSecret_OverrideForStore { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a Client Secret of the test environment is stored
    /// </summary>
    public bool TestClientSecretStored { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.GoId")]
    public string ProductionGoId { get; set; }
    public bool ProductionGoId_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.ClientId")]
    public string ProductionClientId { get; set; }
    public bool ProductionClientId_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.ClientSecret")]
    public string ProductionClientSecret { get; set; }
    public bool ProductionClientSecret_OverrideForStore { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether a Client Secret of the production environment is stored
    /// </summary>
    public bool ProductionClientSecretStored { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.Logo")]
    public int LogoId { get; set; }
    public bool LogoId_OverrideForStore { get; set; }
    public IList<SelectListItem> AvailableLogos { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.PaymentMethodLogos")]
    public IList<string> PaymentMethodLogos { get; set; } = new List<string>();
    public bool PaymentMethodLogos_OverrideForStore { get; set; }

    /// <summary>
    /// Gets or sets the payment method logos to choose from; the shown ones are selected
    /// </summary>
    public IList<SelectListItem> AvailablePaymentMethodLogos { get; set; } = new List<SelectListItem>();

    /// <summary>
    /// Gets or sets the addresses webhooks are received at, one per store of the scope, for the request to GoPay
    /// </summary>
    public IList<string> WebhookUrls { get; set; } = new List<string>();

    /// <summary>
    /// Gets or sets the event types to ask GoPay for
    /// </summary>
    public IList<string> WebhookEventTypes { get; set; } = new List<string>();

    /// <summary>
    /// Gets or sets a value indicating whether the "Advanced" part of the page is folded away
    /// </summary>
    public bool HideAdvancedBlock { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.AcceptedCurrencies")]
    public IList<string> AcceptedCurrencyCodes { get; set; }
    public bool AcceptedCurrencyCodes_OverrideForStore { get; set; }

    /// <summary>
    /// Gets or sets the currencies GoPay can charge; the accepted ones are selected
    /// </summary>
    public IList<SelectListItem> AvailableCurrencies { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.UnacceptedCurrencyBehavior")]
    public int UnacceptedCurrencyBehaviorId { get; set; }
    public bool UnacceptedCurrencyBehaviorId_OverrideForStore { get; set; }
    public IList<SelectListItem> AvailableUnacceptedCurrencyBehaviors { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.FallbackCurrency")]
    public string FallbackCurrencyCode { get; set; }
    public bool FallbackCurrencyCode_OverrideForStore { get; set; }
    public IList<SelectListItem> AvailableFallbackCurrencies { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.AlertEmailEnabled")]
    public bool AlertEmailEnabled { get; set; }
    public bool AlertEmailEnabled_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.AlertEmailAddress")]
    public string AlertEmailAddress { get; set; }
    public bool AlertEmailAddress_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.AlertSmsEnabled")]
    public bool AlertSmsEnabled { get; set; }
    public bool AlertSmsEnabled_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.AlertSmsPhoneNumber")]
    public string AlertSmsPhoneNumber { get; set; }
    public bool AlertSmsPhoneNumber_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.AdditionalFee")]
    public decimal AdditionalFee { get; set; }
    public bool AdditionalFee_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.AdditionalFeePercentage")]
    public bool AdditionalFeePercentage { get; set; }
    public bool AdditionalFeePercentage_OverrideForStore { get; set; }

    [NopResourceDisplayName("Plugins.Payments.GoPay.Fields.DebugLog")]
    public bool DebugLog { get; set; }
    public bool DebugLog_OverrideForStore { get; set; }

    #endregion
}
