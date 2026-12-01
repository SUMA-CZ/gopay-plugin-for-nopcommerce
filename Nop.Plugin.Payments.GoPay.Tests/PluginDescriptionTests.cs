using AwesomeAssertions;
using Newtonsoft.Json.Linq;
using Nop.Core;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests;

/// <summary>
/// plugin.json and the code must tell the same
/// </summary>
[TestFixture]
public class PluginDescriptionTests
{
    private static JObject LoadPluginJson()
    {
        return JObject.Parse(File.ReadAllText(Path.Combine(PluginSource.Directory, "plugin.json")));
    }

    [Test]
    public void SystemNameAndFileNameMatchTheAssembly()
    {
        var plugin = LoadPluginJson();

        plugin.Value<string>("SystemName").Should().Be(GoPayDefaults.SystemName);
        plugin.Value<string>("FileName").Should().Be($"{typeof(GoPayDefaults).Assembly.GetName().Name}.dll");
        plugin.Value<string>("Author").Should().Be("SUMA");
    }

    [Test]
    public void VersionMatchesTheAssemblyVersion()
    {
        //nopCommerce detects an update by this version; the assembly version (the project file) goes into the User-Agent
        LoadPluginJson().Value<string>("Version").Should().Be(GoPayDefaults.PluginVersion);
    }

    [Test]
    public void SupportedVersionsContainTheCurrentNopCommerceVersion()
    {
        LoadPluginJson()["SupportedVersions"].Values<string>().Should().Contain(NopVersion.CURRENT_VERSION);
    }

    [Test]
    public void TheEventLogTaskTypeIsTheTaskClass()
    {
        typeof(GoPayDefaults).Assembly.GetType(GoPayDefaults.EventLogTask.Type).Should().NotBeNull();
        GoPayDefaults.EventLogTask.Period.Should().Be(300);
    }
}
