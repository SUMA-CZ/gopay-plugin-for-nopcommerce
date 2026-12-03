using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc.Razor.Extensions;
using Microsoft.AspNetCore.Razor.Language;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Razor;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Public;

/// <summary>
/// The view of the result pages. The shop compiles it when a page is first shown; here it is compiled the same way
/// (Razor to C#, C# against the assemblies of the shop), so that a mistake in it fails a test. The view is not rendered:
/// what it looks like in the theme is checked in the running shop
/// </summary>
[TestFixture]
public class PaymentResultViewTests
{
    private const string VIEW_PATH = "/Views/Public/PaymentResult.cshtml";

    private static string ViewSource => File.ReadAllText(Path.Combine(PluginSource.Directory, VIEW_PATH.TrimStart('/')));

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

    [Test]
    public void EveryViewOfThePagesIsCoveredHere()
    {
        //_FallbackCurrencyNotice.cshtml and _PaymentMethodLogos.cshtml belong to the checkout
        PluginSource.GetFiles(".cshtml")
            .Select(file => Path.GetRelativePath(PluginSource.Directory, file).Replace('\\', '/'))
            .Where(file => file.StartsWith("Views/Public/") && !file.EndsWith("/_FallbackCurrencyNotice.cshtml") && !file.EndsWith("/_PaymentMethodLogos.cshtml"))
            .Should().Equal(VIEW_PATH.TrimStart('/'));
    }

    [Test]
    public void ViewCompiles()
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

        var document = engine.Process(fileSystem.GetItem(VIEW_PATH, FileKinds.Legacy)).GetCSharpDocument();
        document.Diagnostics.Where(diagnostic => diagnostic.Severity == RazorDiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString())
            .Should().BeEmpty("the view must be valid Razor");

        //the form is a tag helper: it writes the address of the pay-again route and the antiforgery token
        document.GeneratedCode.Should().Contain("FormTagHelper");

        var compilation = CSharpCompilation.Create("PaymentResultView",
            [CSharpSyntaxTree.ParseText(document.GeneratedCode, new CSharpParseOptions(LanguageVersion.Latest))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        compilation.GetDiagnostics().Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString())
            .Should().BeEmpty("the C# of the view must compile against the shop");
    }

    [Test]
    public void PageHasTheMarkupOfTheOrderCompletedPageOfNopCommerce()
    {
        var source = ViewSource;

        source.Should().Contain(@"Layout = ""_ColumnsOne"";");
        source.Should().Contain(@"<div class=""page checkout-page order-completed-page ");
        source.Should().Contain(@"<div class=""page-title"">");
        source.Should().Contain(@"<div class=""page-body checkout-data"">");
        source.Should().Contain(@"<div class=""section order-completed"">");
        source.Should().Contain(@"<div class=""details"">");
        source.Should().Contain(@"<div class=""buttons"">");
        source.Should().Contain("order-completed-continue-button");
    }

    [Test]
    public void PageHasTheOrderNumberTheLinkToTheOrderAndTheContinueButton()
    {
        var source = ViewSource;

        source.Should().Contain(@"@T(""Checkout.OrderNumber""): @Model.CustomOrderNumber");
        source.Should().Contain("Url.RouteUrl(NopRouteNames.Standard.ORDER_DETAILS, new { orderId = Model.OrderId })");
        source.Should().Contain(@"setLocation('@Url.RouteUrl(NopRouteNames.General.HOMEPAGE)')");
        source.Should().Contain(@"@T(""Checkout.ThankYou.Continue"")");
    }

    [Test]
    public void OrderIsShownOnlyWhenTheModelSaysSo()
    {
        var source = ViewSource;
        var orderBlock = source.IndexOf("@if (Model.ShowOrder)", StringComparison.Ordinal);

        orderBlock.Should().BePositive();
        Regex.Matches(source, @"Model\.(CustomOrderNumber|OrderId)").Where(match => match.Index < orderBlock).Should().BeEmpty();

        //outside that block the order is named only by the pay-again form, which the model offers only for a shown order
        var afterOrderBlock = source[source.IndexOf("<div class=\"buttons\">", StringComparison.Ordinal)..];
        Regex.Matches(afterOrderBlock, @"Model\.(CustomOrderNumber|OrderId)").Should().ContainSingle();
        afterOrderBlock.IndexOf("@if (Model.CanPayAgain)", StringComparison.Ordinal)
            .Should().BeLessThan(afterOrderBlock.IndexOf("Model.OrderId", StringComparison.Ordinal));
    }

    [Test]
    public void PayAgainButtonPostsToThePayAgainRoute()
    {
        var form = Regex.Match(ViewSource, @"<form\b[^>]*>").Value;

        form.Should().Contain(@"asp-route=""@GoPayDefaults.Route.PayAgain""");
        form.Should().Contain(@"asp-route-orderId=""@Model.OrderId""");
        form.Should().Contain(@"method=""post""");
        form.Should().NotContain("asp-antiforgery", "the form tag helper adds the token to a post form on its own");
        Regex.Matches(ViewSource, @"<form\b").Should().ContainSingle();
        ViewSource.Should().Contain(@"<button type=""submit"" class=""button-1 pay-again-button"">@Model.PayAgainText</button>");
    }

    [Test]
    public void ViewShowsOnlyTheTextsOfTheModelAndOfNopCommerce()
    {
        //the texts come from the model in the customer's language; nothing GoPay sent can be written by the view
        var source = ViewSource;

        Regex.Matches(source, @"@T\(""([^""]+)""\)").Select(match => match.Groups[1].Value)
            .Should().BeEquivalentTo("Checkout.OrderNumber", "Checkout.PlacedOrderDetails", "Checkout.ThankYou.Continue");
        Regex.Matches(source, @"Model\.(\w+)").Select(match => match.Groups[1].Value).Distinct()
            .Should().BeEquivalentTo("Title", "Text", "Page", "ShowOrder", "CustomOrderNumber", "OrderId", "CanPayAgain", "PayAgainText");
        source.Should().NotContain("Html.Raw");
    }

    [Test]
    public void PageDoesNotRenderTheWidgetZonesOfTheOrderCompletedPage()
    {
        //other plugins report a finished purchase there; an unpaid order is not one
        ViewSource.Should().NotContain("CheckoutCompleted").And.NotContain("WidgetViewComponent").And.NotContain("CheckoutProgress");
    }

    [Test]
    public void BothButtonsHaveTheClassTheThemesStyleOnCheckoutPages()
    {
        var source = ViewSource;

        //the default theme has no rule for "button-2" on a checkout page: such a button is shown as the browser draws it
        source.Should().NotContain("button-2");
        source.Should().Contain(@"class=""button-1 order-completed-continue-button""");
    }
}
