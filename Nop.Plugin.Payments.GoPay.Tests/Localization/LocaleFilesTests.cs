using System.Text.RegularExpressions;
using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Localization;

/// <summary>
/// The text files Localization/en.json and Localization/cs.json: English and Czech must stay in step
/// </summary>
[TestFixture]
public class LocaleFilesTests
{
    private static readonly string[] _languages = ["cs", "en"];

    [Test]
    public void TextsExistForEnglishAndCzechOnly()
    {
        GoPayLocaleService.GetLanguageCodes().Should().BeEquivalentTo(_languages);
    }

    [Test]
    public void ThereIsOneTextFilePerLanguage()
    {
        var directory = Path.Combine(PluginSource.Directory, "Localization");

        Directory.GetFileSystemEntries(directory).Select(Path.GetFileName).Should().BeEquivalentTo("cs.json", "en.json");
    }

    [Test]
    public void BothLanguagesHaveTheSameResourceNames()
    {
        var english = GoPayLocaleService.LoadResources("en").Keys;
        var czech = GoPayLocaleService.LoadResources("cs").Keys;

        english.Should().NotBeEmpty();
        czech.Except(english).Should().BeEmpty("Localization/cs.json must not have resource names that Localization/en.json lacks");
        english.Except(czech).Should().BeEmpty("Localization/en.json must not have resource names that Localization/cs.json lacks");
    }

    [Test]
    public void ResourceNamesAreSorted()
    {
        foreach (var language in _languages)
        {
            var file = Path.Combine(PluginSource.Directory, "Localization", $"{language}.json");
            var names = JObject.Parse(File.ReadAllText(file)).Properties().Select(property => property.Name).ToList();

            names.Should().Equal(names.OrderBy(name => name, StringComparer.Ordinal), $"the names of Localization/{language}.json are kept sorted");
        }
    }

    [Test]
    public void TextFilesLoad()
    {
        //loading throws when a name is there twice, when a name does not belong to the plugin or a value is not a text
        foreach (var language in _languages)
            FluentActions.Invoking(() => GoPayLocaleService.LoadResources(language)).Should().NotThrow();
    }

    [Test]
    public void PaymentOptionHasANameInBothLanguages()
    {
        //the name nopCommerce shows in checkout, on the order and in e-mails; no customer text mentions GoPay (CHK-2)
        GoPayDefaults.FriendlyNameLocaleResource.Should().Be("Plugins.FriendlyName.Payments.GoPay");
        foreach (var language in _languages)
        {
            GoPayLocaleService.LoadResources(language)[GoPayDefaults.FriendlyNameLocaleResource]
                .Should().NotBeNullOrWhiteSpace().And.NotContainEquivalentOf("gopay");
        }
    }

    [Test]
    public void NoTextIsEmpty()
    {
        foreach (var language in _languages)
        {
            GoPayLocaleService.LoadResources(language)
                .Where(resource => string.IsNullOrWhiteSpace(resource.Value))
                .Select(resource => resource.Key)
                .Should().BeEmpty($"every text of '{language}' must have a value");
        }
    }

    [Test]
    public void BothLanguagesUseTheSamePlaceholders()
    {
        var english = GoPayLocaleService.LoadResources("en");
        var czech = GoPayLocaleService.LoadResources("cs");

        foreach (var (name, text) in english)
        {
            if (!czech.TryGetValue(name, out var czechText))
                continue;

            GetPlaceholders(czechText).Should().BeEquivalentTo(GetPlaceholders(text), $"'{name}' must use the same {{0}} placeholders in both languages");
        }
    }

    private static IList<string> GetPlaceholders(string text)
    {
        return Regex.Matches(text, @"\{(\d+)[^}]*\}").Select(match => match.Groups[1].Value).Distinct().OrderBy(index => index).ToList();
    }
}
