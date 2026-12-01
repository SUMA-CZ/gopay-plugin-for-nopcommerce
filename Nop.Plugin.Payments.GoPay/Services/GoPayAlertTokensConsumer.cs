using Nop.Core.Domain.Messages;
using Nop.Services.Events;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the consumer that shows the tokens of the alert message template on its edit page in admin
/// </summary>
public class GoPayAlertTokensConsumer : IConsumer<AdditionalTokensAddedEvent>
{
    #region Methods

    /// <summary>
    /// Handle event
    /// </summary>
    /// <param name="eventMessage">Event</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public Task HandleEventAsync(AdditionalTokensAddedEvent eventMessage)
    {
        if (!GoPayDefaults.AlertMessageTemplateName.Equals(eventMessage.MessageTemplate?.Name, StringComparison.InvariantCultureIgnoreCase))
            return Task.CompletedTask;

        var tokens = GoPayDefaults.AlertToken;
        eventMessage.AddTokens($"%{tokens.Code}%", $"%{tokens.Message}%", $"%{tokens.Store}%", $"%{tokens.Order}%",
            $"%{tokens.PaymentId}%", $"%{tokens.Details}%");

        return Task.CompletedTask;
    }

    #endregion
}
