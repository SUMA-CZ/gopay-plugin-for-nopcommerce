using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Nop.Web.Framework;
using Nop.Web.Framework.Mvc.Routing;
using Nop.Web.Infrastructure;

namespace Nop.Plugin.Payments.GoPay.Infrastructure;

/// <summary>
/// Represents the plugin route provider
/// </summary>
public class RouteProvider : BaseRouteProvider, IRouteProvider
{
    /// <summary>
    /// Register routes
    /// </summary>
    /// <param name="endpointRouteBuilder">Route builder</param>
    public void RegisterRoutes(IEndpointRouteBuilder endpointRouteBuilder)
    {
        var lang = GetLanguageRoutePattern();

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.Configuration,
            pattern: "Admin/GoPay/Configure",
            defaults: new { controller = "GoPay", action = "Configure", area = AreaNames.ADMIN });

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.QuickSetup,
            pattern: "Admin/GoPay/QuickSetup",
            defaults: new { controller = "GoPay", action = "QuickSetup", area = AreaNames.ADMIN });

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.TechnicalDetails,
            pattern: "Admin/GoPay/TechnicalDetails",
            defaults: new { controller = "GoPay", action = "TechnicalDetails", area = AreaNames.ADMIN });

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.CheckStatus,
            pattern: "Admin/GoPay/CheckStatus",
            defaults: new { controller = "GoPay", action = "CheckStatus", area = AreaNames.ADMIN });

        //the addresses given to GoPay carry no language: GoPay calls them as they are
        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.Return,
            pattern: GoPayDefaults.ReturnPath,
            defaults: new { controller = "GoPayPublic", action = "Return" });

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.Notification,
            pattern: GoPayDefaults.NotificationPath,
            defaults: new { controller = "GoPayNotification", action = "Notification" });

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.WebhookRouteName,
            pattern: GoPayDefaults.WebhookPath,
            defaults: new { controller = "GoPayNotification", action = "Webhook" });

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.PaymentFailed,
            pattern: $"{lang}/gopay/payment-failed/{{orderId:min(0)}}",
            defaults: new { controller = "GoPayPublic", action = "PaymentFailed" });

        endpointRouteBuilder.MapControllerRoute(name: GoPayDefaults.Route.PayAgain,
            pattern: $"{lang}/gopay/pay-again/{{orderId:min(0)}}",
            defaults: new { controller = "GoPayPublic", action = "PayAgain" });
    }

    /// <summary>
    /// Gets a priority of route provider
    /// </summary>
    public int Priority => 0;
}
