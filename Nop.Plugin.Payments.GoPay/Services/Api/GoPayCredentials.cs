namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the credentials of one GoPay account (an environment together with a GoID) that a call to GoPay is made with.
/// The values come from the settings of a store; see <see cref="GoPaySettingsProvider"/>
/// </summary>
public class GoPayCredentials
{
    #region Ctor

    public GoPayCredentials(bool isProduction, string goId, string clientId, string clientSecret, bool recordContent = false)
    {
        IsProduction = isProduction;
        GoId = goId;
        ClientId = clientId;
        ClientSecret = clientSecret;
        RecordContent = recordContent;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Gets the key of a GoPay account
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <returns>Account key</returns>
    public static string GetAccountKey(bool isProduction, string goId)
    {
        return $"{(isProduction ? "production" : "test")}:{goId?.Trim()}";
    }

    /// <summary>
    /// Returns the account key; never the secret
    /// </summary>
    /// <returns>Account key</returns>
    public override string ToString()
    {
        return AccountKey;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets a value indicating whether the production environment is addressed; otherwise the test environment
    /// </summary>
    public bool IsProduction { get; }

    /// <summary>
    /// Gets the GoID
    /// </summary>
    public string GoId { get; }

    /// <summary>
    /// Gets the Client ID
    /// </summary>
    public string ClientId { get; }

    /// <summary>
    /// Gets the Client Secret. It must not appear in logs, order notes, messages or pages
    /// </summary>
    public string ClientSecret { get; }

    /// <summary>
    /// Gets a value indicating whether the content of the requests and of the answers is recorded (the debug log is on)
    /// </summary>
    public bool RecordContent { get; }

    /// <summary>
    /// Gets the key of the account
    /// </summary>
    public string AccountKey => GetAccountKey(IsProduction, GoId);

    /// <summary>
    /// Gets the address of the GoPay Payments API of the environment
    /// </summary>
    public string ServiceUrl => IsProduction ? GoPayDefaults.ServiceUrl.Production : GoPayDefaults.ServiceUrl.Test;

    #endregion
}
