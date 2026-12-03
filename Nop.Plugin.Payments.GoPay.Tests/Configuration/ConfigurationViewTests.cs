using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Razor.Extensions;
using Microsoft.AspNetCore.Razor.Language;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Razor;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Configuration;

/// <summary>
/// The views of the plugin, above all those of the configuration page and of the quick setup, which share their fields.
/// The shop compiles a view when it is first needed; here they are compiled the same way (Razor to C#, C# against the assemblies
/// of the shop), so that a mistake in them fails a test. The views are not rendered
/// </summary>
[TestFixture]
public class ConfigurationViewTests
{
    private const string VIEW_PATH = "/Views/Admin/Configure.cshtml";

    /// <summary>
    /// The source of the configuration page with its partial views put in
    /// </summary>
    private static string ViewSource => Regex.Replace(ReadView(VIEW_PATH), @"<partial name=""~/Plugins/Payments\.GoPay(/[^""]+)"" />", match => ReadView(match.Groups[1].Value));

    private static string ReadView(string path)
    {
        return File.ReadAllText(Path.Combine(PluginSource.Directory, path.TrimStart('/')));
    }

    /// <summary>
    /// Everything the test run has loaded or can load: .NET, ASP.NET Core, nopCommerce and the plugin
    /// </summary>
    private static List<MetadataReference> GetReferences()
    {
        return ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();
    }

    [TestCase(VIEW_PATH, "NopEditorTagHelper", "NopOverrideStoreCheckboxHelper", "NopLabelTagHelper", "PartialTagHelper")]
    [TestCase("/Views/Admin/QuickSetup.cshtml", "PartialTagHelper")]
    [TestCase("/Views/Admin/_ConnectionFields.cshtml", "NopEditorTagHelper", "NopOverrideStoreCheckboxHelper", "NopLabelTagHelper")]
    [TestCase("/Views/Admin/_CheckoutFields.cshtml", "NopSelectTagHelper", "NopOverrideStoreCheckboxHelper", "NopLabelTagHelper")]
    [TestCase("/Views/Admin/_CurrenciesFields.cshtml", "NopSelectTagHelper", "NopOverrideStoreCheckboxHelper", "NopLabelTagHelper")]
    [TestCase("/Views/Admin/_AlertsFields.cshtml", "NopEditorTagHelper", "NopOverrideStoreCheckboxHelper", "NopLabelTagHelper")]
    [TestCase("/Views/Admin/_Webhooks.cshtml")]
    [TestCase("/Views/Admin/_Checklist.cshtml")]
    [TestCase("/Views/Admin/_OrderBlock.cshtml", "NopCardTagHelper")]
    [TestCase("/Views/Admin/TechnicalDetails.cshtml")]
    [TestCase("/Views/Public/_FallbackCurrencyNotice.cshtml")]
    [TestCase("/Views/Public/PaymentResult.cshtml")]
    public void ViewCompiles(string viewPath, params string[] tagHelpers)
    {
        var references = GetReferences();
        references.Should().NotBeEmpty();

        //the plugin folder is the root, so the view gets the plugin's own _ViewImports.cshtml and no other, as in the shop
        var fileSystem = RazorProjectFileSystem.Create(PluginSource.Directory);
        var engine = RazorProjectEngine.Create(RazorConfiguration.Default, fileSystem, builder =>
        {
            RazorExtensions.Register(builder);
            builder.Features.Add(new DefaultMetadataReferenceFeature { References = references });
            builder.Features.Add(new CompilationTagHelperFeature());
            builder.Features.Add(new DefaultTagHelperDescriptorProvider());
            builder.Features.Add(new ViewComponentTagHelperDescriptorProvider());
            builder.SetCSharpLanguageVersion(LanguageVersion.Latest);
        });

        var document = engine.Process(fileSystem.GetItem(viewPath, FileKinds.Legacy)).GetCSharpDocument();
        document.Diagnostics.Where(diagnostic => diagnostic.Severity == RazorDiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString())
            .Should().BeEmpty("the view must be valid Razor");

        //the tag helpers were found: their elements became C#, they are not written out as text
        foreach (var tagHelper in tagHelpers)
            document.GeneratedCode.Should().Contain(tagHelper);

        var compilation = CSharpCompilation.Create("ConfigurationView",
            [CSharpSyntaxTree.ParseText(document.GeneratedCode, new CSharpParseOptions(LanguageVersion.Latest))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString())
            .Should().BeEmpty("the C# of the view must compile against the shop");
    }

    [Test]
    public void ClientSecretInputsAreWrittenByHandAndAlwaysEmpty()
    {
        //each input is on one line
        var inputs = Regex.Matches(ViewSource, @"<input\b[^\n]*NameFor\(model => model\.\w*ClientSecret\)[^\n]*").Select(match => match.Value).ToList();

        inputs.Should().HaveCount(2, "one Client Secret per environment");
        inputs.Should().OnlyContain(input => input.Contains(@"value="""""), "the field is always rendered empty");
        inputs.Should().OnlyContain(input => !input.Contains("asp-for"), "an input bound to the model would get the posted value back");
        inputs.Should().ContainSingle(input => input.Contains("model.TestClientSecret"));
        inputs.Should().ContainSingle(input => input.Contains("model.ProductionClientSecret"));
        inputs.Should().OnlyContain(input => input.Contains(@"type=""text""") && input.Contains(@"autocomplete=""off""") && input.Contains(@"spellcheck=""false"""),
            "a browser offers to store what is typed into a password field, and keeps or checks what is typed into others");
    }

    [Test]
    public void NoViewHasAPasswordField()
    {
        foreach (var file in PluginSource.GetFiles(".cshtml"))
            File.ReadAllText(file).Should().NotContain(@"type=""password""", $"a browser offers to store what is typed into it ({Path.GetFileName(file)})");
    }

    [Test]
    public void NoOtherElementOfTheViewWritesAClientSecret()
    {
        //the label, the override checkbox and the validation message may name the property; an editor or an expression must not
        Regex.Matches(ViewSource, @"<(nop-editor|nop-textarea|nop-select|input|select|textarea)\b[^\n]*asp-for=""[^""]*ClientSecret[^""]*""")
            .Select(match => match.Value)
            .Should().BeEmpty();
        Regex.Matches(ViewSource, @"Model\.\w*ClientSecret\b(?!Stored)").Select(match => match.Value).Should().BeEmpty();
    }

    [Test]
    public void StoredClientSecretIsShownAsHidden()
    {
        foreach (var environment in new[] { "Test", "Production" })
        {
            Regex.Matches(ViewSource, $@"<input\b[^\n]*model\.{environment}ClientSecret\b[^\n]*placeholder=""@\(Model\.{environment}ClientSecretStored \? T\(""Plugins\.Payments\.GoPay\.Fields\.ClientSecret\.Hidden""\)\.Text : null\)""")
                .Should().ContainSingle();
        }
    }

    [Test]
    public void EnvironmentIsChosenByTwoRadioButtonsTheStoreOverrideControls()
    {
        var radioButtons = Regex.Matches(ViewSource, @"<input type=""radio""[^\n]*NameFor\(model => model\.UseProduction\)[^\n]*").Select(match => match.Value).ToList();

        radioButtons.Should().HaveCount(2);
        radioButtons.Should().ContainSingle(input => input.Contains(@"value=""false"" checked=""@(!Model.UseProduction)"""));
        radioButtons.Should().ContainSingle(input => input.Contains(@"value=""true"" checked=""@Model.UseProduction"""));
        ViewSource.Should().Contain(@"asp-for=""UseProduction_OverrideForStore"" asp-parent-container=""gopay-environment""").And.Contain(@"id=""gopay-environment""");
    }

    [Test]
    public void EveryLinkOfTheChecklistToAPartOfThePageHasItsCard()
    {
        var parts = GoPayDefaults.AdminPath.ConfigurationPart;
        foreach (var part in new[] { parts.Connection, parts.Currencies, parts.Alerts })
            ViewSource.Should().Contain($@"<nop-card asp-name=""{part.Split('#')[1]}""");
    }

    [Test]
    public void EverySettingHasAnOverrideCheckboxForTheSelectedStore()
    {
        var settingNames = typeof(GoPaySettings).GetProperties().Select(property => property.Name).ToList();
        var overrides = Regex.Matches(ViewSource, @"<nop-override-store-checkbox asp-for=""(\w+)_OverrideForStore""")
            .Select(match => match.Groups[1].Value.Replace("BehaviorId", "Behavior").Replace("LogoId", "Logo"))
            .ToList();

        overrides.Should().BeEquivalentTo(settingNames);
        Regex.Matches(ViewSource, "<nop-override-store-checkbox ").Count
            .Should().Be(Regex.Matches(ViewSource, @"asp-store-scope=""@Model\.ActiveStoreScopeConfiguration""").Count);
    }

    [Test]
    public void FormPostsTheSaveButtonTheActionWaitsFor()
    {
        ViewSource.Should().Contain(@"<form asp-controller=""GoPay"" asp-action=""Configure"" method=""post"">");
        ViewSource.Should().Contain(@"<button type=""submit"" name=""save""");
        ViewSource.Should().Contain(@"Layout = ""_AdminLayout"";");
        ViewSource.Should().Contain("@await Component.InvokeAsync(typeof(StoreScopeConfigurationViewComponent))");
    }

    [Test]
    public void PartsOfThePageComeInTheOrderOfTheSpecification()
    {
        var view = ViewSource;
        var positions = new[] { "Status", "Connection", "Checkout", "Currencies", "Alerts", "Advanced" }
            .Select(part => view.IndexOf($"T(\"Plugins.Payments.GoPay.Configuration.{part}\")", StringComparison.Ordinal))
            .ToList();

        positions.Should().NotContain(-1).And.BeInAscendingOrder();
        view.Should().Contain("asp-hide=\"@Model.HideAdvancedBlock\"", "the Advanced part is folded away by default");
        view.Should().Contain("Plugins.Payments.GoPay.Configuration.Status.TestCustomers", "the page tells how to keep customers from the test gateway");
        view.Should().Contain("asp-for=\"LogoId\"");
        view.Should().Contain("asp-for=\"PaymentMethodLogos\"");
    }

    [Test]
    public void PaymentMethodLogosAreCheckboxesTheStoreOverrideControls()
    {
        Regex.Matches(ViewSource, @"<input type=""checkbox""[^\n]*name=""@Html\.NameFor\(model => model\.PaymentMethodLogos\)"" value=""@logo\.Value"" checked=""@logo\.Selected"" />")
            .Should().ContainSingle();
        ViewSource.Should().Contain(@"asp-for=""PaymentMethodLogos_OverrideForStore"" asp-parent-container=""gopay-payment-method-logos""")
            .And.Contain(@"id=""gopay-payment-method-logos""");
    }

    [Test]
    public void PaymentMethodLogosInCheckoutAreMovedIntoTheOptionFoundByItsSystemName()
    {
        var view = ReadView("/Views/Public/_PaymentMethodLogos.cshtml");

        view.Should().Contain(@"<template id=""gopay-payment-method-logos"">", "without the script nothing is shown");
        view.Should().Contain(@"input[type=""radio""][name=""paymentmethod""][value=""@GoPayDefaults.SystemName""]", "the option is found by its value, not by its position");
        view.Should().Contain("radio.closest('li')").And.Contain("querySelector('.payment-details')");
        view.Should().NotContain("asp-location", "one-page checkout loads the step by AJAX: the script has to stay where it is");
        view.Should().NotContain("$(", "the script does not depend on jQuery");
        view.Should().NotContain("http", "the logos come from the plugin folder");
    }
}
