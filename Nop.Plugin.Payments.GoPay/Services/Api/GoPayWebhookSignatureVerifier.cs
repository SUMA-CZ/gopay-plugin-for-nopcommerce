using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the check of the signature of a webhook: the header X-GoPay-Signature holds a JSON Web Signature in compact
/// form with the payload left out ("protected..signature", RFC 7515 Appendix F) over the exact bytes of the request body,
/// made with RS256 and a key named by "kid"
/// </summary>
public static class GoPayWebhookSignatureVerifier
{
    #region Constants

    private const string ALGORITHM = "RS256";

    #endregion

    #region Utilities

    /// <summary>
    /// Decode base64url text
    /// </summary>
    /// <param name="value">Text</param>
    /// <returns>Bytes; null when the text is not base64url</returns>
    private static byte[] Decode(string value)
    {
        if (string.IsNullOrEmpty(value))
            return null;

        try
        {
            var base64 = value.Replace('-', '+').Replace('_', '/');

            return Convert.FromBase64String(base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '='));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Write a value of a signature that was not checked into a text: anybody can send one, so nothing that could make up
    /// lines of its own in a log stays, and not more than <see cref="GoPayDefaults.UnverifiedValueLength"/> characters
    /// </summary>
    /// <param name="value">Value</param>
    /// <returns>Value to write</returns>
    private static string Describe(string value)
    {
        var characters = (value ?? string.Empty)
            .Where(character => !char.IsControl(character) && char.GetUnicodeCategory(character) is not (UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Format or UnicodeCategory.Surrogate))
            .Take(GoPayDefaults.UnverifiedValueLength + 1)
            .ToArray();

        return characters.Length <= GoPayDefaults.UnverifiedValueLength
            ? new string(characters)
            : $"{new string(characters[..GoPayDefaults.UnverifiedValueLength])}...";
    }

    /// <summary>
    /// Encode bytes as base64url text without padding
    /// </summary>
    /// <param name="value">Bytes</param>
    /// <returns>Text</returns>
    private static string Encode(byte[] value)
    {
        return Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    #endregion

    #region Methods

    /// <summary>
    /// Read the identifier of the key a signature was made with
    /// </summary>
    /// <param name="signature">Value of the header X-GoPay-Signature</param>
    /// <param name="keyId">Key identifier; null when the signature cannot be read</param>
    /// <param name="reason">Why the signature cannot be used; null when it can</param>
    /// <returns>True when the signature has the expected form and algorithm</returns>
    public static bool TryReadKeyId(string signature, out string keyId, out string reason)
    {
        keyId = null;
        reason = null;
        if (string.IsNullOrWhiteSpace(signature))
        {
            reason = "the header X-GoPay-Signature is missing";

            return false;
        }

        var parts = signature.Trim().Split('.');
        if (parts.Length != 3 || parts[0].Length == 0 || parts[1].Length != 0 || parts[2].Length == 0)
        {
            reason = "the signature does not have the form protected..signature";

            return false;
        }

        var header = Decode(parts[0]);
        if (header is null || !GoPayJson.TryParse(Encoding.UTF8.GetString(header), out var json))
        {
            reason = "the protected header of the signature cannot be read";

            return false;
        }

        //only the algorithm GoPay documents: a signature that names another one (or none) is never checked with it
        var algorithm = GoPayJson.GetString(json, "alg");
        if (!string.Equals(algorithm, ALGORITHM, StringComparison.Ordinal))
        {
            reason = $"the signature names the algorithm '{Describe(algorithm)}', not {ALGORITHM}";

            return false;
        }

        keyId = GoPayJson.GetString(json, "kid");
        if (string.IsNullOrWhiteSpace(keyId))
        {
            reason = "the signature names no key";

            return false;
        }

        return true;
    }

    /// <summary>
    /// Check the signature of a webhook
    /// </summary>
    /// <param name="signature">Value of the header X-GoPay-Signature</param>
    /// <param name="body">Request body exactly as it was received</param>
    /// <param name="keys">Public keys of GoPay</param>
    /// <param name="reason">Why the signature was refused; null when it is valid</param>
    /// <returns>True when the body was signed with one of the keys</returns>
    public static bool Verify(string signature, byte[] body, IEnumerable<SigningKey> keys, out string reason)
    {
        if (!TryReadKeyId(signature, out var keyId, out reason))
            return false;

        var key = keys?.FirstOrDefault(candidate => string.Equals(candidate?.KeyId, keyId, StringComparison.Ordinal));
        if (key is null)
        {
            reason = $"the key '{Describe(keyId)}' is not among GoPay's signing keys";

            return false;
        }

        var parts = signature.Trim().Split('.');
        var (modulus, exponent, signatureBytes) = (Decode(key.Modulus), Decode(key.Exponent), Decode(parts[2]));
        if (modulus is null || exponent is null || signatureBytes is null ||
            !string.Equals(key.KeyType ?? "RSA", "RSA", StringComparison.OrdinalIgnoreCase))
        {
            reason = "the key or the signature cannot be read";

            return false;
        }

        try
        {
            //the signing input of a detached signature: the protected header, a dot and the payload as base64url
            var signingInput = Encoding.ASCII.GetBytes($"{parts[0]}.{Encode(body ?? [])}");
            using var rsa = RSA.Create();
            rsa.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = exponent });
            if (rsa.VerifyData(signingInput, signatureBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                return true;
        }
        catch (CryptographicException)
        {
            reason = "the key or the signature cannot be used";

            return false;
        }

        reason = "the signature does not match the body";

        return false;
    }

    #endregion
}
