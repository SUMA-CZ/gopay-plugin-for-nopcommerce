using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for the records of the GoPay payments created by the plugin
/// </summary>
public class GoPayPaymentRecordService
{
    #region Fields

    private readonly IRepository<GoPayPayment> _paymentRepository;

    #endregion

    #region Ctor

    public GoPayPaymentRecordService(IRepository<GoPayPayment> paymentRepository)
    {
        _paymentRepository = paymentRepository;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Insert a payment record
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task InsertAsync(GoPayPayment payment)
    {
        await _paymentRepository.InsertAsync(payment, false);
    }

    /// <summary>
    /// Update a payment record
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task UpdateAsync(GoPayPayment payment)
    {
        await _paymentRepository.UpdateAsync(payment, false);
    }

    /// <summary>
    /// Get a payment record by its identifier
    /// </summary>
    /// <param name="id">Payment record identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment record; null when there is none
    /// </returns>
    public virtual async Task<GoPayPayment> GetByIdAsync(int id)
    {
        return await _paymentRepository.GetByIdAsync(id, null);
    }

    /// <summary>
    /// Get a payment record by the payment identifier GoPay gave
    /// </summary>
    /// <param name="goPayPaymentId">GoPay payment identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment record; null when the shop does not know the payment
    /// </returns>
    public virtual async Task<GoPayPayment> GetByGoPayPaymentIdAsync(string goPayPaymentId)
    {
        //the identifier can come from anybody. What does not fit the column, or holds a character no identifier has
        //(PostgreSQL refuses a NUL), is not a payment of the shop
        if (string.IsNullOrWhiteSpace(goPayPaymentId) || goPayPaymentId.Length > GoPayDefaults.ColumnLength.GoPayPaymentId || goPayPaymentId.Any(char.IsControl))
            return null;

        return await _paymentRepository.Table.FirstOrDefaultAsync(payment => payment.GoPayPaymentId == goPayPaymentId);
    }

    /// <summary>
    /// Get the payment records of an order
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment records, newest first
    /// </returns>
    public virtual async Task<IList<GoPayPayment>> GetByOrderIdAsync(int orderId)
    {
        return await _paymentRepository.GetAllAsync(query => query
            .Where(payment => payment.OrderId == orderId)
            .OrderByDescending(payment => payment.Id), null);
    }

    /// <summary>
    /// Get the payment records whose stored state is not closed (see <see cref="GoPayDefaults.PaymentState.Closed"/>)
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment records
    /// </returns>
    public virtual async Task<IList<GoPayPayment>> GetOpenAsync()
    {
        var closedStates = GoPayDefaults.PaymentState.Closed.ToList();

        return await _paymentRepository.GetAllAsync(query => query
            .Where(payment => !closedStates.Contains(payment.State))
            .OrderBy(payment => payment.Id), null);
    }

    #endregion
}
