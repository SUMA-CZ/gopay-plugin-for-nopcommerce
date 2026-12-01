using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.GoPay.Models.Admin;

/// <summary>
/// Represents the "Technical details" page: everything about the connection to GoPay except the secrets
/// </summary>
public record TechnicalDetailsModel : BaseNopModel
{
    #region Properties

    /// <summary>
    /// Gets or sets the version of the plugin
    /// </summary>
    public string PluginVersion { get; set; }

    /// <summary>
    /// Gets or sets the release of GoPay's documentation the plugin was checked against
    /// </summary>
    public string DocumentationRelease { get; set; }

    /// <summary>
    /// Gets or sets the version of nopCommerce
    /// </summary>
    public string NopVersion { get; set; }

    /// <summary>
    /// Gets or sets the name, the state and the times of the schedule task that reads the event log
    /// </summary>
    public string EventLogTask { get; set; }

    /// <summary>
    /// Gets or sets the configured environments
    /// </summary>
    public IList<EnvironmentModel> Environments { get; set; } = new List<EnvironmentModel>();

    /// <summary>
    /// Gets or sets the addresses the plugin gives to GoPay, per store
    /// </summary>
    public IList<AddressesModel> Addresses { get; set; } = new List<AddressesModel>();

    /// <summary>
    /// Gets or sets the last exchanges with GoPay, newest first
    /// </summary>
    public IList<ExchangeModel> Exchanges { get; set; } = new List<ExchangeModel>();

    /// <summary>
    /// Gets or sets everything above as plain text, for a bug report
    /// </summary>
    public string Text { get; set; }

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents a configured environment
    /// </summary>
    public record EnvironmentModel : BaseNopModel
    {
        public bool IsProduction { get; set; }

        public bool IsActive { get; set; }

        public string ApiUrl { get; set; }

        public string GoId { get; set; }

        public string ClientId { get; set; }

        public bool ClientSecretStored { get; set; }

        /// <summary>
        /// Gets or sets the values of the account, as name and value, in the order they are shown
        /// </summary>
        public IList<(string Name, string Value)> Values { get; set; } = new List<(string, string)>();
    }

    /// <summary>
    /// Represents the addresses given to GoPay for a store
    /// </summary>
    public record AddressesModel : BaseNopModel
    {
        public string StoreName { get; set; }

        public string ReturnUrl { get; set; }

        public string NotificationUrl { get; set; }

        public string WebhookUrl { get; set; }
    }

    /// <summary>
    /// Represents an exchange with GoPay
    /// </summary>
    public record ExchangeModel : BaseNopModel
    {
        public string CreatedOnUtc { get; set; }

        public string Direction { get; set; }

        public string Environment { get; set; }

        public string Request { get; set; }

        public int? StatusCode { get; set; }

        public int DurationMilliseconds { get; set; }

        public string Error { get; set; }

        public string RequestContent { get; set; }

        public string ResponseContent { get; set; }
    }

    #endregion
}
