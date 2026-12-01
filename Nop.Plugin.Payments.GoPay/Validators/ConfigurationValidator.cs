using FluentValidation;
using Nop.Core;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Services.Localization;
using Nop.Web.Framework.Validators;

namespace Nop.Plugin.Payments.GoPay.Validators;

/// <summary>
/// Represents the configuration model validator
/// </summary>
public class ConfigurationValidator : BaseNopValidator<ConfigurationModel>
{
    #region Ctor

    public ConfigurationValidator(GoPayAdminModelFactory modelFactory,
        ILocalizationService localizationService)
    {
        RuleFor(model => model.AdditionalFee)
            .GreaterThanOrEqualTo(decimal.Zero)
            .WithMessageAwait(localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.AdditionalFee.NotNegative"));

        //the other rules look at the settings as they would be saved: with a store selected, the values that are not overridden
        //for the store are not in the posted model, and a Client Secret left empty stands for the stored one
        RuleFor(model => model).CustomAsync(async (model, context, _) =>
        {
            var settings = await modelFactory.PrepareSettingsAsync(model);

            var environments = new[]
            {
                (settings.TestGoId, settings.TestClientId, settings.TestClientSecret,
                    nameof(ConfigurationModel.TestGoId), nameof(ConfigurationModel.TestClientId), nameof(ConfigurationModel.TestClientSecret)),
                (settings.ProductionGoId, settings.ProductionClientId, settings.ProductionClientSecret,
                    nameof(ConfigurationModel.ProductionGoId), nameof(ConfigurationModel.ProductionClientId), nameof(ConfigurationModel.ProductionClientSecret))
            };
            foreach (var (goId, clientId, clientSecret, goIdName, clientIdName, clientSecretName) in environments)
            {
                //an environment is either left empty or filled in completely
                if (string.IsNullOrEmpty(goId) && string.IsNullOrEmpty(clientId) && string.IsNullOrEmpty(clientSecret))
                    continue;

                if (string.IsNullOrEmpty(goId))
                    context.AddFailure(goIdName, await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.GoId.Required"));
                else if (!goId.All(char.IsAsciiDigit))
                    context.AddFailure(goIdName, await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.GoId.Invalid"));

                if (string.IsNullOrEmpty(clientId))
                    context.AddFailure(clientIdName, await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.ClientId.Required"));

                if (string.IsNullOrEmpty(clientSecret))
                    context.AddFailure(clientSecretName, await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.ClientSecret.Required"));
            }

            if (!string.IsNullOrEmpty(settings.AlertEmailAddress) && !CommonHelper.IsValidEmail(settings.AlertEmailAddress))
            {
                context.AddFailure(nameof(ConfigurationModel.AlertEmailAddress),
                    await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.AlertEmailAddress.Invalid"));
            }

            if (settings.AlertSmsEnabled && string.IsNullOrEmpty(settings.AlertSmsPhoneNumber))
            {
                context.AddFailure(nameof(ConfigurationModel.AlertSmsPhoneNumber),
                    await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.AlertSmsPhoneNumber.Required"));
            }

            if (settings.UnacceptedCurrencyBehavior != UnacceptedCurrencyBehavior.ChargeFallbackCurrency)
                return;

            if (string.IsNullOrEmpty(settings.FallbackCurrencyCode))
            {
                context.AddFailure(nameof(ConfigurationModel.FallbackCurrencyCode),
                    await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.FallbackCurrency.Required"));
            }
            else if (!settings.AcceptedCurrencyCodes.Contains(settings.FallbackCurrencyCode))
            {
                context.AddFailure(nameof(ConfigurationModel.FallbackCurrencyCode),
                    await localizationService.GetResourceAsync("Plugins.Payments.GoPay.Fields.FallbackCurrency.NotAccepted"));
            }
        });
    }

    #endregion
}
