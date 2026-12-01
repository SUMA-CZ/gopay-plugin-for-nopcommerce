using System.Security.Cryptography;
using System.Text;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Tests.Webhooks;

/// <summary>
/// Stands in for GoPay signing its webhooks: an RSA key generated for the test, its public part as a JWK,
/// and signatures in the detached form GoPay documents ("protected..signature" over the bytes of the body)
/// </summary>
public sealed class WebhookSigner : IDisposable
{
    private readonly RSA _rsa = RSA.Create(2048);

    public WebhookSigner(string keyId = "sign-2026-02")
    {
        KeyId = keyId;
    }

    public string KeyId { get; }

    public SigningKey PublicKey
    {
        get
        {
            var parameters = _rsa.ExportParameters(false);

            return new SigningKey { KeyType = "RSA", KeyId = KeyId, Algorithm = "RS256", Modulus = Encode(parameters.Modulus), Exponent = Encode(parameters.Exponent) };
        }
    }

    public static string Encode(byte[] value)
    {
        return Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public string Sign(string body, string algorithm = "RS256", string keyId = null)
    {
        return Sign(Encoding.UTF8.GetBytes(body), algorithm, keyId);
    }

    public string Sign(byte[] body, string algorithm = "RS256", string keyId = null)
    {
        var header = Encode(Encoding.UTF8.GetBytes($"{{\"alg\":\"{algorithm}\",\"kid\":\"{keyId ?? KeyId}\"}}"));
        var signature = _rsa.SignData(Encoding.ASCII.GetBytes($"{header}.{Encode(body)}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        return $"{header}..{Encode(signature)}";
    }

    public void Dispose()
    {
        _rsa.Dispose();
    }
}
