using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that lets an effect be applied to an order exactly once.
/// Whoever wants to apply an effect claims its key first; the unique index on the key lets one caller through,
/// whatever number of requests and application instances try at the same moment
/// </summary>
public class GoPayClaimService
{
    #region Fields

    private readonly IRepository<GoPayClaim> _claimRepository;

    #endregion

    #region Ctor

    public GoPayClaimService(IRepository<GoPayClaim> claimRepository)
    {
        _claimRepository = claimRepository;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Try to claim an effect. The claim is won by the caller whose insert of the key got through.
    /// An insert that fails is followed by a read of the key: when the row exists somebody else has the effect;
    /// when it does not exist the failure is a real error and is rethrown.
    /// A claim that was not completed within <see cref="GoPayDefaults.StaleClaimAge"/> is taken over:
    /// it is deleted by a conditional delete and only the caller whose delete removed the row claims it anew
    /// </summary>
    /// <param name="claimKey">Key of the effect, see the claim keys in <see cref="GoPayDefaults"/></param>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the caller has the effect and must apply it; false when the caller must not apply it
    /// </returns>
    public virtual Task<bool> TryClaimAsync(string claimKey, int orderId)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Mark a claim as completed: the effect was applied (or was found not to apply) and is never taken over
    /// </summary>
    /// <param name="claimKey">Key of the effect</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task CompleteAsync(string claimKey)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get a claim
    /// </summary>
    /// <param name="claimKey">Key of the effect</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the claim; null when nobody has claimed the effect
    /// </returns>
    public virtual Task<GoPayClaim> GetAsync(string claimKey)
    {
        throw new NotImplementedException();
    }

    #endregion
}
