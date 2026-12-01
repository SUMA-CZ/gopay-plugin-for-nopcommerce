using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.GoPay.Models.Admin;

/// <summary>
/// Represents a step of the quick setup. The values are those of the configuration page; the quick setup has no setting of its own
/// </summary>
public record QuickSetupModel : BaseNopModel
{
    #region Properties

    /// <summary>
    /// Gets or sets the number of the step, from 1
    /// </summary>
    public int Step { get; set; }

    /// <summary>
    /// Gets or sets the number of steps
    /// </summary>
    public int StepCount { get; set; }

    /// <summary>
    /// Gets or sets the configuration: shown with its current values, posted with the values of the step
    /// </summary>
    public ConfigurationModel Configuration { get; set; } = new();

    /// <summary>
    /// Gets or sets the checklist; only in the last step
    /// </summary>
    public ChecklistModel Checklist { get; set; }

    /// <summary>
    /// Gets or sets the addresses webhooks are received at, one per store, for the request to GoPay
    /// </summary>
    public IList<string> WebhookUrls { get; set; } = new List<string>();

    /// <summary>
    /// Gets or sets the event types to ask GoPay for
    /// </summary>
    public IList<string> WebhookEventTypes { get; set; } = new List<string>();

    #endregion
}
