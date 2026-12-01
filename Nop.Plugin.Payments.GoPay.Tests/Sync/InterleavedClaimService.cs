using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// The claim service with places where a test can act as "another request": right before and right after a claim is tried,
/// right before a claim is completed. The test database has one connection, so two status checks cannot really run
/// in parallel there; with this the orders in which they can interleave are played one by one, each time the same way
/// (the technique of Storage/InterleavedRepository, one level up). An exception thrown from a hook is the death of the request at that place
/// </summary>
public class InterleavedClaimService : GoPayClaimService
{
    public InterleavedClaimService(IRepository<GoPayClaim> claimRepository) : base(claimRepository)
    {
    }

    /// <summary>
    /// Gets or sets what happens right before a claim is tried (claim key)
    /// </summary>
    public Func<string, Task> BeforeTryClaim { get; set; }

    /// <summary>
    /// Gets or sets what happens right after a claim was tried (claim key, whether the claim was won)
    /// </summary>
    public Func<string, bool, Task> AfterTryClaim { get; set; }

    /// <summary>
    /// Gets or sets what happens right before a claim is completed (claim key)
    /// </summary>
    public Func<string, Task> BeforeComplete { get; set; }

    public override async Task<bool> TryClaimAsync(string claimKey, int orderId)
    {
        if (BeforeTryClaim is not null)
            await BeforeTryClaim(claimKey);

        var won = await base.TryClaimAsync(claimKey, orderId);

        if (AfterTryClaim is not null)
            await AfterTryClaim(claimKey, won);

        return won;
    }

    public override async Task CompleteAsync(string claimKey)
    {
        if (BeforeComplete is not null)
            await BeforeComplete(claimKey);

        await base.CompleteAsync(claimKey);
    }
}
