using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the access tokens held in the memory of this application instance. Tokens are never stored anywhere else
/// </summary>
/// <remarks>
/// This class is registered as a singleton
/// </remarks>
public class GoPayTokenCache
{
    #region Methods

    /// <summary>
    /// Get the access token held for the credentials
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>Access token; null when none is held</returns>
    public virtual AccessToken Get(GoPayCredentials credentials)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Hold an access token for the credentials
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="accessToken">Access token</param>
    public virtual void Set(GoPayCredentials credentials, AccessToken accessToken)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Forget the access token held for the credentials
    /// </summary>
    /// <param name="credentials">Credentials</param>
    public virtual void Remove(GoPayCredentials credentials)
    {
        throw new NotImplementedException();
    }

    #endregion
}
