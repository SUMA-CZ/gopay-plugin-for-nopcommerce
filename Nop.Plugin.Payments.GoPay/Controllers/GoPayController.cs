using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Payments.GoPay.Controllers;

/// <summary>
/// Represents the admin controller of the plugin. Every action requires the permission to manage payment methods
/// </summary>
[AuthorizeAdmin]
[Area(AreaNames.ADMIN)]
[AutoValidateAntiforgeryToken]
public class GoPayController : BasePaymentController
{
    #region Fields

    private readonly GoPayAdminModelFactory _modelFactory;

    #endregion

    #region Ctor

    public GoPayController(GoPayAdminModelFactory modelFactory)
    {
        _modelFactory = modelFactory;
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> Configure()
    {
        var model = await _modelFactory.PrepareConfigurationModelAsync();

        return View("~/Plugins/Payments.GoPay/Views/Admin/Configure.cshtml", model);
    }

    [HttpPost, ActionName("Configure")]
    [FormValueRequired("save")]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        //nothing is saved until package 1.4 implements the page
        return await Configure();
    }

    #endregion
}
