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
    /// Write a note about a payment to its order, once: whoever gets the claim writes it. The note is the plain sentence
    /// followed by GoPay's own values, hidden from the customer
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
        var note = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Sync.Note", payment.StoreId,
            payment.GoPayPaymentId, sentence, goPayValues);
        if (!await _claimService.TryClaimAsync(claimKey, payment.OrderId))
            return (false, note);

        //a claim taken over from a request that did not finish can have its note written already
        var notes = await _orderService.GetOrderNotesByOrderIdAsync(payment.OrderId);
        if (notes.All(orderNote => orderNote.Note != note))
        {
            await _orderService.InsertOrderNoteAsync(new OrderNote
            {
                OrderId = payment.OrderId,
                Note = note,
                DisplayToCustomer = false,
                CreatedOnUtc = DateTime.UtcNow
            });
        }

        if (afterNote is not null)
            await afterNote(note);

        await _claimService.CompleteAsync(claimKey);

        return (true, note);
    }

    #endregion
}
