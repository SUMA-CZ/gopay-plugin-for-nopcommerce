namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the one place where secrets are removed and customer contact data are masked before anything is recorded
/// </summary>
public static class GoPayRedactor
{
    /// <summary>
    /// Remove the secrets (Authorization header, client_secret, access_token, payment_secret) and mask the customer
    /// contact data (e-mail, phone, name, address) in the content of a request or of an answer
    /// </summary>
    /// <param name="content">Content: JSON, a form-encoded body or request headers</param>
    /// <returns>Content that is safe to store and to show</returns>
    public static string Redact(string content)
    {
        throw new NotImplementedException();
    }
}
