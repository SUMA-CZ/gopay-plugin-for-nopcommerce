using Nop.Core;

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents the right to apply one effect to an order. The unique key lets exactly one caller through,
/// whatever number of requests and application instances try at the same moment
/// </summary>
public class GoPayClaim : BaseEntity
{
    /// <summary>
    /// Gets or sets the key of the effect (unique), see the claim keys in <see cref="GoPayDefaults"/>
    /// </summary>
    public string ClaimKey { get; set; }

    /// <summary>
    /// Gets or sets the order identifier
    /// </summary>
    public int OrderId { get; set; }

    /// <summary>
    /// Gets or sets the date and time the claim was made
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the effect was applied; null while it is being applied
    /// </summary>
    public DateTime? CompletedOnUtc { get; set; }
}
