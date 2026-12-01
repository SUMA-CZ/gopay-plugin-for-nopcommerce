using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents an event GoPay recorded. It carries identifiers only; the current state is always read from GoPay
/// </summary>
public class EventDetails
{
    #region Properties

    /// <summary>
    /// Gets or sets the identifier of the event
    /// </summary>
    [JsonProperty(PropertyName = "id")]
    public string Id { get; set; }

    /// <summary>
    /// Gets or sets the event type, as the string GoPay sent (for example payments.paid)
    /// </summary>
    [JsonProperty(PropertyName = "type")]
    public string Type { get; set; }

    /// <summary>
    /// Gets or sets the date and time the event occurred (UTC)
    /// </summary>
    [JsonProperty(PropertyName = "occurred_at")]
    public DateTime OccurredAt { get; set; }

    /// <summary>
    /// Gets or sets the identifiers of the entities the event concerns
    /// </summary>
    [JsonProperty(PropertyName = "data")]
    public EventData Data { get; set; }

    #endregion
}
