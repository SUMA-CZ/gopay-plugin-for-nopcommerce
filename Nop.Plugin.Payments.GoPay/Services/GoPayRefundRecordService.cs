using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for the records of the GoPay refunds the plugin knows
/// </summary>
public class GoPayRefundRecordService
{
    #region Fields

    private readonly IRepository<GoPayRefund> _refundRepository;

    #endregion

    #region Ctor

    public GoPayRefundRecordService(IRepository<GoPayRefund> refundRepository)
    {
        _refundRepository = refundRepository;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get a value indicating whether a refund counts against what is left of its payment: every refund that did not fail
    /// </summary>
    /// <param name="refund">Refund record</param>
    /// <returns>True when the refund was settled or can still be</returns>
    public static bool Counts(GoPayRefund refund)
    {
        return refund.State != GoPayDefaults.RefundState.FAILED;
    }

    /// <summary>
    /// Get a value indicating whether a refund waits for GoPay: it was not settled yet and can still be
    /// </summary>
    /// <param name="refund">Refund record</param>
    /// <returns>True when GoPay is to be asked about the refund</returns>
    public static bool IsWaiting(GoPayRefund refund)
    {
        return refund.BookedOnUtc is null && Counts(refund);
    }

    /// <summary>
    /// Get a value indicating whether a refund was recorded on its order
    /// </summary>
    /// <param name="refund">Refund record</param>
    /// <returns>True when the refunded amount of the order includes the refund</returns>
    public static bool IsRecordedOnOrder(GoPayRefund refund)
    {
        return refund.BookedOnUtc is not null && refund.OrderRefundedAmountBefore is not null;
    }

    /// <summary>
    /// Store a refund unless a refund with the same GoPay identifier is stored already
    /// </summary>
    /// <param name="refund">Refund record</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the stored record: the passed one, or the one that was there before
    /// </returns>
    public virtual async Task<GoPayRefund> GetOrInsertAsync(GoPayRefund refund)
    {
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentException.ThrowIfNullOrWhiteSpace(refund.GoPayRefundId, nameof(refund));

        var existingRefund = await GetByGoPayRefundIdAsync(refund.GoPayRefundId);
        if (existingRefund is not null)
            return existingRefund;

        try
        {
            await _refundRepository.InsertAsync(refund, false);

            return refund;
        }
        catch
        {
            //each database driver reports a duplicate key with its own exception, so the row is looked for instead:
            //it exists - another request stored the refund meanwhile; it does not exist - the insert failed for another reason
            existingRefund = await GetByGoPayRefundIdAsync(refund.GoPayRefundId);
            if (existingRefund is null)
                throw;

            return existingRefund;
        }
    }

    /// <summary>
    /// Update a refund record
    /// </summary>
    /// <param name="refund">Refund record</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task UpdateAsync(GoPayRefund refund)
    {
        await _refundRepository.UpdateAsync(refund, false);
    }

    /// <summary>
    /// Get a refund record by the refund identifier GoPay gave
    /// </summary>
    /// <param name="goPayRefundId">GoPay refund identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the refund record; null when the shop does not know the refund
    /// </returns>
    public virtual async Task<GoPayRefund> GetByGoPayRefundIdAsync(string goPayRefundId)
    {
        if (string.IsNullOrWhiteSpace(goPayRefundId))
            return null;

        return await _refundRepository.Table.FirstOrDefaultAsync(refund => refund.GoPayRefundId == goPayRefundId);
    }

    /// <summary>
    /// Get the refund records of a payment
    /// </summary>
    /// <param name="paymentRecordId">Identifier of the record of the payment</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the refund records, oldest first
    /// </returns>
    public virtual async Task<IList<GoPayRefund>> GetByPaymentRecordIdAsync(int paymentRecordId)
    {
        //always read from the database: what is left of a payment is computed from these rows
        return await _refundRepository.Table
            .Where(refund => refund.PaymentRecordId == paymentRecordId)
            .OrderBy(refund => refund.Id)
            .ToListAsync();
    }

    /// <summary>
    /// Get the refund records of an order
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the refund records, oldest first
    /// </returns>
    public virtual async Task<IList<GoPayRefund>> GetByOrderIdAsync(int orderId)
    {
        return await _refundRepository.Table
            .Where(refund => refund.OrderId == orderId)
            .OrderBy(refund => refund.Id)
            .ToListAsync();
    }

    /// <summary>
    /// Get the refund records GoPay has not settled yet, as far as the shop knows (see <see cref="IsWaiting"/>)
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the refund records, oldest first
    /// </returns>
    public virtual async Task<IList<GoPayRefund>> GetWaitingAsync()
    {
        return await _refundRepository.Table
            .Where(refund => refund.BookedOnUtc == null && refund.State != GoPayDefaults.RefundState.FAILED)
            .OrderBy(refund => refund.Id)
            .ToListAsync();
    }

    #endregion
}
