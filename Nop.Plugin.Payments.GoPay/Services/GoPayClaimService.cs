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

    #region Utilities

    /// <summary>
    /// Insert a claim. The database decides: of any number of inserts of one key the unique index lets one through
    /// </summary>
    /// <param name="claimKey">Key of the effect</param>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains null when the claim was inserted; otherwise the claim that is in the way
    /// </returns>
    protected virtual async Task<GoPayClaim> InsertOrGetExistingAsync(string claimKey, int orderId)
    {
        try
        {
            await _claimRepository.InsertAsync(new GoPayClaim
            {
                ClaimKey = claimKey,
                OrderId = orderId,
                CreatedOnUtc = DateTime.UtcNow
            }, false);

            return null;
        }
        catch
        {
            //each database driver reports a duplicate key with its own exception, so the row is looked for instead:
            //it exists - somebody else has the effect; it does not exist - the insert failed for another reason
            var existingClaim = await GetAsync(claimKey);
            if (existingClaim is null)
                throw;

            return existingClaim;
        }
    }

    /// <summary>
    /// Delete a claim that was left uncompleted. The database decides: of any number of deletes one removes the row
    /// </summary>
    /// <param name="staleClaim">Claim that was read and found left uncompleted</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when this call removed the claim
    /// </returns>
    protected virtual async Task<bool> DeleteStaleAsync(GoPayClaim staleClaim)
    {
        var claimId = staleClaim.Id;

        try
        {
            //exactly the row that was read, and only while it is still uncompleted: the database evaluates the condition again,
            //so a claim completed in the meantime stays, and a claim made anew (another row) is not touched
            return await _claimRepository.DeleteAsync(claim => claim.Id == claimId && claim.CompletedOnUtc == null) > 0;
        }
        catch
        {
            //a database may refuse one of two simultaneous deletes instead of reporting that it removed nothing
            //(nopCommerce runs the delete in a serializable transaction); as with the insert, the row tells which it was
            var existingClaim = await GetAsync(staleClaim.ClaimKey);
            if (existingClaim is not null && existingClaim.Id == claimId && existingClaim.CompletedOnUtc is null)
                throw;

            return false;
        }
    }

    /// <summary>
    /// Get a value indicating whether a claim was left uncompleted for longer than <see cref="GoPayDefaults.StaleClaimAge"/>
    /// </summary>
    /// <param name="claim">Claim</param>
    /// <returns>True when the claim may be taken over</returns>
    protected virtual bool IsStale(GoPayClaim claim)
    {
        return claim.CompletedOnUtc is null && claim.CreatedOnUtc < DateTime.UtcNow - GoPayDefaults.StaleClaimAge;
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
    public virtual async Task<bool> TryClaimAsync(string claimKey, int orderId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(claimKey);

        //a repeated signal finds the claim already made; reading first spares the database a failing insert.
        //The read decides nothing when it finds no row: then the insert does
        var existingClaim = await GetAsync(claimKey) ?? await InsertOrGetExistingAsync(claimKey, orderId);
        if (existingClaim is null)
            return true;

        if (!IsStale(existingClaim))
            return false;

        //whoever made the claim did not finish (the process died): take it over
        if (!await DeleteStaleAsync(existingClaim))
            return false;

        return await InsertOrGetExistingAsync(claimKey, orderId) is null;
    }

    /// <summary>
    /// Mark a claim as completed: the effect was applied (or was found not to apply) and is never taken over
    /// </summary>
    /// <param name="claimKey">Key of the effect</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task CompleteAsync(string claimKey)
    {
        var claim = await GetAsync(claimKey);

        //nothing to do when nobody holds the claim, and the time of the first completion is kept
        if (claim is null || claim.CompletedOnUtc is not null)
            return;

        claim.CompletedOnUtc = DateTime.UtcNow;
        await _claimRepository.UpdateAsync(claim, false);
    }

    /// <summary>
    /// Give up a claim, so that the next caller can have it: one that is held only while something is being done
    /// (see <see cref="GoPayDefaults.GetRefundBookingClaimKey"/>), or one of an effect that was found not to apply now.
    /// This method never throws: a claim that could not be given up is taken over once it is stale
    /// </summary>
    /// <param name="claim">Claim of the caller. A claim somebody else made anew under the same key is another row and stays</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task ReleaseAsync(GoPayClaim claim)
    {
        if (claim is null)
            return;

        try
        {
            await _claimRepository.DeleteAsync(claim, false);
        }
        catch
        {
            //see above
        }
    }

    /// <summary>
    /// Get a claim
    /// </summary>
    /// <param name="claimKey">Key of the effect</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the claim; null when nobody has claimed the effect
    /// </returns>
    public virtual async Task<GoPayClaim> GetAsync(string claimKey)
    {
        if (string.IsNullOrWhiteSpace(claimKey))
            return null;

        //always read from the database: a cached claim would let an effect through twice
        return await _claimRepository.Table.FirstOrDefaultAsync(claim => claim.ClaimKey == claimKey);
    }

    #endregion
}
