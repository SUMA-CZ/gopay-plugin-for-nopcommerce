using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents one page of events, newest first
/// </summary>
public class EventList
{
    #region Properties

    /// <summary>
    /// Gets or sets the events of the page
    /// </summary>
    [JsonProperty(PropertyName = "items")]
    public List<EventDetails> Items { get; set; }

    /// <summary>
    /// Gets or sets the full address of the next page; absent on the last page
    /// </summary>
    [JsonProperty(PropertyName = "next_page_url")]
    public string NextPageUrl { get; set; }

    #endregion
}
