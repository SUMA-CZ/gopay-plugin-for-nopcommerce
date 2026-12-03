using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that writes the order notes about what GoPay reported, each of them once
/// </summary>
public class GoPayNoteService
{
    #region Fields

    private readonly GoPayClaimService _claimService;
    private readonly GoPayLocaleService _localeService;
    private readonly IOrderService _orderService;

    #endregion

    #region Ctor

    public GoPayNoteService(GoPayClaimService claimService,
        GoPayLocaleService localeService,
        IOrderService orderService)
    {
        _claimService = claimService;
        _localeService = localeService;
        _orderService = orderService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get the note about a payment: the plain sentence followed by GoPay's own values, in the default language of the store of the payment
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="sentence">Plain sentence</param>
    /// <param name="goPayValues">GoPay's own values</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the note
    /// </returns>
    public virtual async Task<string> GetNoteAsync(GoPayPayment payment, string sentence, string goPayValues)
    {
        return await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Sync.Note", payment.StoreId,
            payment.GoPayPaymentId, sentence, goPayValues);
    }

    /// <summary>
    /// Write a note about a payment to its order, hidden from the customer. Only the owner of the claim the note belongs to may call it.
    /// A claim taken over from a request that did not finish can have its note written already; then nothing is written
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="note">Note</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task WriteAsync(GoPayPayment payment, string note)
    {
        var notes = await _orderService.GetOrderNotesByOrderIdAsync(payment.OrderId);
        if (notes.Any(orderNote => orderNote.Note == note))
            return;

        await _orderService.InsertOrderNoteAsync(new OrderNote
        {
            OrderId = payment.OrderId,
            Note = note,
            DisplayToCustomer = false,
            CreatedOnUtc = DateTime.UtcNow
        });
    }

    /// <summary>
    /// Write a note about a payment to its order, once: whoever gets the claim writes it
    /// </summary>
    /// <param name="claimKey">Key of the claim of the note</param>
    /// <param name="payment">Payment record</param>
    /// <param name="sentence">Plain sentence</param>
    /// <param name="goPayValues">GoPay's own values</param>
    /// <param name="afterNote">What belongs to the note and happens once with it (an alert, a log entry)</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when this call had the claim; the note as written
    /// </returns>
    public virtual async Task<(bool Written, string Note)> WriteOnceAsync(string claimKey, GoPayPayment payment, string sentence, string goPayValues,
        Func<string, Task> afterNote = null)
    {
        var note = await GetNoteAsync(payment, sentence, goPayValues);
        if (!await _claimService.TryClaimAsync(claimKey, payment.OrderId))
            return (false, note);

        await WriteAsync(payment, note);

        if (afterNote is not null)
            await afterNote(note);

        await _claimService.CompleteAsync(claimKey);

        return (true, note);
    }

    #endregion
}
