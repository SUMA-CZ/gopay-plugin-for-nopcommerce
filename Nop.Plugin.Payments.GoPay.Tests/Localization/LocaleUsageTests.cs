using System.Text.RegularExpressions;
using AwesomeAssertions;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Localization;

/// <summary>
/// Every resource name written in the code and the views of the plugin must exist in the text files.
/// The source files (.cs, .cshtml) are searched for "Plugins.Payments.GoPay.…" and "Enums.Nop.Plugin.Payments.GoPay.…".
/// A name that ends with a dot (the fixed start of a name built at run time, as in $"Plugins.Payments.GoPay.Alerts.{code}")
/// needs at least one resource that starts with it
/// </summary>
[TestFixture]
public class LocaleUsageTests
{
    private static readonly Regex _resourceNameRegex = new(@"(?:Plugins\.Payments\.GoPay|Enums\.Nop\.Plugin\.Payments\.GoPay)\.[A-Za-z0-9_.\-]*", RegexOptions.Compiled);
    private static readonly Regex _displayNameRegex = new(@"NopResourceDisplayName\(""([^""]+)""\)", RegexOptions.Compiled);

    /// <summary>
    /// Resource names found in the source, with the files they are in
    /// </summary>
    private static Dictionary<string, List<string>> FindUsedNames(Regex regex, int group = 0)
    {
        var names = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in PluginSource.GetFiles(".cs", ".cshtml"))
        {
            foreach (Match match in regex.Matches(File.ReadAllText(file)))
            {
                var name = match.Groups[group].Value;
                if (!names.TryGetValue(name, out var files))
                    names[name] = files = new List<string>();

                files.Add(Path.GetRelativePath(PluginSource.Directory, file));
            }
        }

        return names;
    }

    private static bool IsNameStart(string name)
    {
        return name.EndsWith('.');
    }

    [Test]
    public void SourceFilesAreFound()
    {
        PluginSource.GetFiles(".cs").Should().Contain(file => file.EndsWith("GoPayDefaults.cs"));
        PluginSource.GetFiles(".cshtml").Should().Contain(file => file.EndsWith("_ViewImports.cshtml"));
    }

    [Test]
    public void EveryResourceNameUsedInCodeAndViewsExists()
    {
        var resources = GoPayLocaleService.LoadResources("en");
        var missing = new List<string>();

        foreach (var (name, files) in FindUsedNames(_resourceNameRegex))
        {
            //the bare prefix is not a resource name
            if (name.Equals($"{GoPayDefaults.LocaleResourcePrefix}.", StringComparison.OrdinalIgnoreCase) ||
                name.Equals($"{GoPayDefaults.EnumLocaleResourcePrefix}.", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var exists = IsNameStart(name)
                ? resources.Keys.Any(resourceName => resourceName.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                : resources.ContainsKey(name);
            if (!exists)
                missing.Add($"{name} ({string.Join(", ", files.Distinct())})");
        }

        missing.Should().BeEmpty("every resource name used in the code and the views must be in Localization/en.json (and cs.json)");
    }

    [Test]
    public void EveryFieldLabelHasAHint()
    {
        var resources = GoPayLocaleService.LoadResources("en");

        FindUsedNames(_displayNameRegex, 1).Keys
            .Where(name => name.StartsWith(GoPayDefaults.LocaleResourcePrefix, StringComparison.OrdinalIgnoreCase))
            .Where(name => !resources.ContainsKey($"{name}.Hint"))
            .Should().BeEmpty("a field labelled with NopResourceDisplayName needs the resource '<name>.Hint' for its tooltip");
    }

    [Test]
    public void ReportResourceNamesNobodyUses()
    {
        var usedNames = FindUsedNames(_resourceNameRegex).Keys.ToList();
        var unused = GoPayLocaleService.LoadResources("en").Keys
            .Where(name => !name.Equals(GoPayDefaults.FriendlyNameLocaleResource, StringComparison.OrdinalIgnoreCase))
            .Where(name => !usedNames.Any(usedName => IsNameStart(usedName)
                ? name.StartsWith(usedName, StringComparison.OrdinalIgnoreCase)
                : name.Equals(usedName, StringComparison.OrdinalIgnoreCase) || name.Equals($"{usedName}.Hint", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        //not a failure: a name can be built in a way this search does not see. The list is there to be looked at
        if (unused.Any())
            Assert.Warn($"Resource names not found in the code or the views: {string.Join(", ", unused)}");
    }
}
