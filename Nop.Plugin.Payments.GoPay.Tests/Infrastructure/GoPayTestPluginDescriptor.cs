using Newtonsoft.Json;
using Nop.Services.Plugins;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// Describes the plugin to nopCommerce in tests. nopCommerce would build the plugin class from its container,
/// which does not know the services of the plugin; this descriptor hands out the instance built by the test context instead
/// </summary>
public class GoPayTestPluginDescriptor : PluginDescriptor
{
    /// <summary>
    /// Gets or sets the function that builds the plugin class
    /// </summary>
    [JsonIgnore]
    public Func<GoPayPaymentMethod> Factory { get; set; }

    public override TPlugin Instance<TPlugin>()
    {
        var instance = Factory() as TPlugin;
        if (instance is not null)
            instance.PluginDescriptor = this;

        return instance;
    }
}
