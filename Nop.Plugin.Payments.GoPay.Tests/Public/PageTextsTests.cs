using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Public;

/// <summary>
/// The texts of the result pages (RET-4, CHK-2): every page has its own heading and explanation in both languages,
/// in plain words that do not assume the customer knows GoPay
/// </summary>
[TestFixture]
public class PageTextsTests
{
    private const string PREFIX = "Plugins.Payments.GoPay.Pages.";

    private static readonly string[] _languages = ["en", "cs"];

    private static IDictionary<string, string> LoadPageTexts(string language)
    {
        return GoPayLocaleService.LoadResources(language)
            .Where(text => text.Key.StartsWith(PREFIX, StringComparison.Ordinal))
            .ToDictionary(text => text.Key, text => text.Value);
    }

    [Test]
    public void EveryPageHasAHeadingAndAnExplanationInBothLanguages()
    {
        foreach (var language in _languages)
        {
            var texts = LoadPageTexts(language);
            foreach (var page in Enum.GetValues<PaymentResultPage>())
            {
                texts.Should().ContainKey($"{PREFIX}{page}.Title", $"the page {page} needs a heading in '{language}'");
                texts.Should().ContainKey($"{PREFIX}{page}.Text", $"the page {page} needs an explanation in '{language}'");
            }

            texts.Should().ContainKey($"{PREFIX}PayAgain").And.ContainKey($"{PREFIX}ContinuePaying");
        }
    }

    [Test]
    public void PagesHaveNoOtherTexts()
    {
        var expected = Enum.GetValues<PaymentResultPage>()
            .SelectMany(page => new[] { $"{PREFIX}{page}.Title", $"{PREFIX}{page}.Text" })
            .Append($"{PREFIX}PayAgain")
            .Append($"{PREFIX}ContinuePaying");

        foreach (var language in _languages)
            LoadPageTexts(language).Keys.Should().BeEquivalentTo(expected);
    }

    [Test]
    public void EveryPageHasItsOwnWording()
    {
        foreach (var language in _languages)
        {
            var texts = LoadPageTexts(language);
            var explanations = Enum.GetValues<PaymentResultPage>().Select(page => texts[$"{PREFIX}{page}.Text"]).ToList();
            explanations.Should().OnlyHaveUniqueItems();

            var headings = Enum.GetValues<PaymentResultPage>().Select(page => texts[$"{PREFIX}{page}.Title"]).ToList();
            headings.Should().OnlyHaveUniqueItems();
        }
    }

    [Test]
    public void NoTextAssumesTheCustomerKnowsGoPayOrShowsItsCodes()
    {
        var forbidden = new[]
        {
            "gopay", "gateway",
            GoPayDefaults.PaymentState.CREATED, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, GoPayDefaults.PaymentState.PAID,
            GoPayDefaults.PaymentState.CANCELED, GoPayDefaults.PaymentState.TIMEOUTED, GoPayDefaults.PaymentState.REFUNDED,
            GoPayDefaults.PaymentState.PARTIALLY_REFUNDED, GoPayDefaults.PaymentState.AUTHORIZED
        };

        foreach (var language in _languages)
        {
            foreach (var (name, text) in LoadPageTexts(language))
            {
                text.Should().NotContainEquivalentOf("gopay", $"'{name}' is read by a customer");
                text.Should().NotContainEquivalentOf("gateway", $"'{name}' is read by a customer");
                foreach (var code in forbidden.Skip(2))
                    text.Should().NotContain(code, $"'{name}' must not show a code of GoPay");
                text.Should().NotContain("{", $"'{name}' has no placeholder");
            }
        }
    }

    [Test]
    public void PagesSayWhatTheSpecificationAsksFor()
    {
        var texts = LoadPageTexts("en");

        texts[$"{PREFIX}Waiting.Title"].Should().Be("We are waiting for your payment");
        texts[$"{PREFIX}Waiting.Text"].Should().Contain("as soon as your bank confirms");
        texts[$"{PREFIX}NotCompleted.Title"].Should().Be("Payment was not completed");
        texts[$"{PREFIX}Cancelled.Title"].Should().Be("Payment cancelled");
        texts[$"{PREFIX}Failed.Title"].Should().Be("Payment failed");
        texts[$"{PREFIX}TimedOut.Title"].Should().Be("Payment failed: the time to pay ran out");
        texts[$"{PREFIX}Verifying.Title"].Should().Be("We are verifying your payment");
        texts[$"{PREFIX}OrderCancelled.Text"].Should().Contain("cancelled");
        texts[$"{PREFIX}OrderCancelledPaid.Text"].Should().Contain("get in touch");
        texts[$"{PREFIX}ThankYou.Title"].Should().Be("Thank you");
        texts[$"{PREFIX}ThankYou.Text"].Should().Be("We will confirm your order by e-mail.");
    }
}
