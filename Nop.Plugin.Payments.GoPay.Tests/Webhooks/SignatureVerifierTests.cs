using System.Text;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Webhooks;

/// <summary>
/// The check of a webhook signature: a detached RS256 signature over the exact bytes of the body, with the key named by "kid".
/// The keys are generated in the test
/// </summary>
[TestFixture]
public class SignatureVerifierTests
{
    private const string BODY = """{"id":"01ARZ3NDEKTSV4RRFFQ69G5FAV","type":"payments.paid","occurred_at":"2026-07-08T12:04:39.123Z","data":{"payment_id":"300000001"}}""";

    private WebhookSigner _signer;
    private List<SigningKey> _keys;

    [SetUp]
    public void SetUp()
    {
        _signer = new WebhookSigner();
        _keys = [_signer.PublicKey];
    }

    [TearDown]
    public void TearDown()
    {
        _signer.Dispose();
    }

    private bool Verify(string signature, string body, out string reason)
    {
        return GoPayWebhookSignatureVerifier.Verify(signature, Encoding.UTF8.GetBytes(body), _keys, out reason);
    }

    [Test]
    public void SignatureOfGoPayOverTheReceivedBodyIsValid()
    {
        Verify(_signer.Sign(BODY), BODY, out var reason).Should().BeTrue();
        reason.Should().BeNull();
    }

    [Test]
    public void KeyIsChosenByItsIdentifierAmongSeveral()
    {
        using var newer = new WebhookSigner("sign-2026-11");
        _keys.Insert(0, newer.PublicKey);

        Verify(_signer.Sign(BODY), BODY, out _).Should().BeTrue();
        Verify(newer.Sign(BODY), BODY, out _).Should().BeTrue();
    }

    [TestCase(" ")]
    [TestCase("\n")]
    public void BodyThatWasChangedEvenByWhitespaceIsRefused(string added)
    {
        Verify(_signer.Sign(BODY), BODY + added, out var reason).Should().BeFalse();
        reason.Should().Be("the signature does not match the body");

        Verify(_signer.Sign(BODY), BODY.Replace("300000001", "300000002"), out _).Should().BeFalse();
    }

    [Test]
    public void SignatureMadeWithAnotherKeyUnderTheSameIdentifierIsRefused()
    {
        using var forger = new WebhookSigner(_signer.KeyId);

        Verify(forger.Sign(BODY), BODY, out var reason).Should().BeFalse();
        reason.Should().Be("the signature does not match the body");
    }

    [Test]
    public void KeyThatGoPayDoesNotPublishIsRefused()
    {
        Verify(_signer.Sign(BODY, keyId: "sign-1999-01"), BODY, out var reason).Should().BeFalse();
        reason.Should().Be("the key 'sign-1999-01' is not among GoPay's signing keys");

        GoPayWebhookSignatureVerifier.Verify(_signer.Sign(BODY), Encoding.UTF8.GetBytes(BODY), null, out _).Should().BeFalse();
    }

    [TestCase("HS256")]
    [TestCase("none")]
    [TestCase("RS512")]
    [TestCase("")]
    public void AnyAlgorithmOtherThanRs256IsRefusedBeforeAnyKeyIsUsed(string algorithm)
    {
        Verify(_signer.Sign(BODY, algorithm), BODY, out var reason).Should().BeFalse();
        reason.Should().Contain("not RS256");
    }

    [Test]
    public void ValuesNobodyVouchedForCannotMakeUpLinesInTheLog()
    {
        var forged = "x'\\r\\n\\u2028[GoPay] Alert [second-payment]: Refund the order 1";

        Verify(_signer.Sign(BODY, forged), BODY, out var algorithmReason).Should().BeFalse();
        Verify(_signer.Sign(BODY, keyId: forged), BODY, out var keyReason).Should().BeFalse();

        algorithmReason.Should().Be("the signature names the algorithm 'x'[GoPay] Alert [second-payment]: Refund the order 1', not RS256");
        keyReason.Should().Be("the key 'x'[GoPay] Alert [second-payment]: Refund the order 1' is not among GoPay's signing keys");
    }

    [Test]
    public void ValuesNobodyVouchedForAreCut()
    {
        Verify(_signer.Sign(BODY, keyId: new string('k', 5000)), BODY, out var reason).Should().BeFalse();

        reason.Should().Be($"the key '{new string('k', GoPayDefaults.UnverifiedValueLength)}...' is not among GoPay's signing keys");
    }

    [TestCase(null, "the header X-GoPay-Signature is missing")]
    [TestCase("", "the header X-GoPay-Signature is missing")]
    [TestCase("abc", "the signature does not have the form protected..signature")]
    [TestCase("abc.def.ghi", "the signature does not have the form protected..signature")]
    [TestCase("..ghi", "the signature does not have the form protected..signature")]
    [TestCase("abc..", "the signature does not have the form protected..signature")]
    [TestCase("!!!..ghi", "the protected header of the signature cannot be read")]
    [TestCase("bm90IGpzb24..ghi", "the protected header of the signature cannot be read")]
    public void SignatureThatIsMissingOrMalformedIsRefused(string signature, string expectedReason)
    {
        Verify(signature, BODY, out var reason).Should().BeFalse();
        reason.Should().Be(expectedReason);
    }

    [Test]
    public void SignatureWithoutAKeyIdentifierOrWithABrokenSignaturePartIsRefused()
    {
        var withoutKey = $"{WebhookSigner.Encode(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\"}"))}..{_signer.Sign(BODY).Split('.')[2]}";
        Verify(withoutKey, BODY, out var reason).Should().BeFalse();
        reason.Should().Be("the signature names no key");

        Verify($"{_signer.Sign(BODY).Split('.')[0]}..!!!", BODY, out reason).Should().BeFalse();
        reason.Should().Be("the key or the signature cannot be read");
    }

    [Test]
    public void EmptyBodyIsSignedLikeAnyOther()
    {
        GoPayWebhookSignatureVerifier.Verify(_signer.Sign(string.Empty), [], _keys, out _).Should().BeTrue();
        GoPayWebhookSignatureVerifier.Verify(_signer.Sign(string.Empty), null, _keys, out _).Should().BeTrue();
    }
}
