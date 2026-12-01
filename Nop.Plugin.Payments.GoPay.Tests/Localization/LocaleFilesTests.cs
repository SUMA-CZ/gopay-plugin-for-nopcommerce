using System.Text.RegularExpressions;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Localization;

/// <summary>
/// The text files Localization/{language}/{area}.json: English and Czech must stay in step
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
    public void BothLanguagesHaveTheSameAreas()
    {
        GoPayLocaleService.GetAreas("cs").Should().BeEquivalentTo(GoPayLocaleService.GetAreas("en"));
        GoPayLocaleService.GetAreas("en").Should().NotBeEmpty();
    }

    [Test]
    public void EveryAreaHasTheSameResourceNamesInBothLanguages()
    {
        foreach (var area in GoPayLocaleService.GetAreas("en"))
        {
            var english = GoPayLocaleService.LoadResources("en", area).Keys;
            var czech = GoPayLocaleService.LoadResources("cs", area).Keys;

            czech.Except(english).Should().BeEmpty($"Localization/cs/{area}.json must not have resource names that Localization/en/{area}.json lacks");
            english.Except(czech).Should().BeEmpty($"Localization/en/{area}.json must not have resource names that Localization/cs/{area}.json lacks");
        }
    }

    [Test]
    public void NoResourceNameIsInTwoAreas()
    {
        //loading the merged texts throws when a name is in more than one file, when a name has a wrong prefix or a value is not a text
        foreach (var language in _languages)
            FluentActions.Invoking(() => GoPayLocaleService.LoadResources(language)).Should().NotThrow();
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
