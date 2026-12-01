namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the reason why a status check did not end as <see cref="GoPaySyncOutcome.Synchronized"/>
/// </summary>
public enum GoPaySyncFailure
{
    /// <summary>
    /// Nothing failed
    /// </summary>
    None = 0,

    /// <summary>
    /// Not checked: the credentials of the environment and the GoID the payment was created with are no longer stored
    /// </summary>
    CredentialsMissing = 1,

    /// <summary>
    /// Not checked: GoPay rejected the credentials (401)
    /// </summary>
    CredentialsRejected = 2,

    /// <summary>
    /// Not checked: GoPay did not answer (unreachable or too slow)
    /// </summary>
    NoAnswer = 3,

    /// <summary>
    /// Not checked: GoPay answered with an error other than rejected credentials or an unknown payment,
    /// or its answer could not be read
    /// </summary>
    GoPayError = 4,

    /// <summary>
    /// GoPay reports the payment as paid and another request holds the right to mark the order as paid,
    /// but was not seen to finish. The order is brought in step by the next signal
    /// </summary>
    EffectInProgress = 5,

    /// <summary>
    /// The check failed inside the shop (for example the database could not be written)
    /// </summary>
    Error = 6,

    /// <summary>
    /// Refused: the order number, the amount or the currency GoPay reports differ from the payment the shop created
    /// </summary>
    PaymentMismatch = 7,

    /// <summary>
    /// Refused: the payment method of the order is not this plugin. GoPay was not asked
    /// </summary>
    ForeignPaymentMethod = 8,

    /// <summary>
    /// Refused: the order of the payment no longer exists. GoPay was not asked
    /// </summary>
    OrderNotFound = 9,

    /// <summary>
    /// Not checked: GoPay does not know the payment under the environment and the GoID it was created with (404)
    /// </summary>
    PaymentNotFound = 10
}
