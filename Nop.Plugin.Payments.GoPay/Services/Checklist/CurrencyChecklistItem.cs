using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Directory;
using Nop.Services.Helpers;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "there is a currency to charge for every customer the merchant means to serve"
/// </summary>
public class CurrencyChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly ICurrencyService _currencyService;

    #endregion

    #region Ctor

    public CurrencyChecklistItem(ICurrencyService currencyService,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _currencyService = currencyService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Evaluate the item
    /// </summary>
    /// <param name="context">What the checklist is evaluated for</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the findings
    /// </returns>
    public override async Task<IList<GoPayChecklistResult>> CheckAsync(GoPayChecklistContext context)
    {
        var results = new List<GoPayChecklistResult>();
        var settings = context.Settings;
        var accepted = (settings.AcceptedCurrencyCodes ?? new List<string>())
            .Where(code => GoPayDefaults.SupportedCurrencies.Contains(code?.Trim(), StringComparer.OrdinalIgnoreCase))
            .Select(code => code.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();
        if (!accepted.Any())
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.ConfigurationPart.Currencies, "Currency.NoneAccepted"));

            return results;
        }

        //the currencies customers can shop in
        var shopCurrencies = (await _currencyService.GetAllCurrenciesAsync(storeId: context.StoreScope))
            .Select(currency => currency.CurrencyCode?.Trim().ToUpperInvariant())
            .Where(code => !string.IsNullOrEmpty(code))
            .Distinct()
            .ToList();

        //the fallback currency does not have to be one customers shop in, but the shop has to know it and its rate
        var notAccepted = shopCurrencies.Except(accepted).ToList();
        var chargesFallback = settings.UnacceptedCurrencyBehavior == UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
        var fallbackWorks = false;
        var fallbackCode = settings.FallbackCurrencyCode?.Trim().ToUpperInvariant();
        if (chargesFallback)
        {
            var fallback = string.IsNullOrEmpty(fallbackCode) ? null : await _currencyService.GetCurrencyByCodeAsync(fallbackCode);
            if (string.IsNullOrEmpty(fallbackCode) || !accepted.Contains(fallbackCode))
                results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.ConfigurationPart.Currencies, "Currency.FallbackNotAccepted", fallbackCode));
            else if (fallback is null)
                results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.Currencies, "Currency.FallbackNotInShop", fallbackCode));
            else if (fallback.Rate <= decimal.Zero)
                results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.Currencies, "Currency.FallbackNoRate", fallbackCode));
            else
                fallbackWorks = true;

            if (fallbackWorks && notAccepted.Any())
                results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "Currency.ChargedInFallback", string.Join(", ", notAccepted), fallbackCode));
        }

        //a currency nobody shops in is of use only as the fallback
        var notInShop = accepted.Except(shopCurrencies).Where(code => !fallbackWorks || code != fallbackCode).ToList();
        if (notInShop.Any())
            results.Insert(0, await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.Currencies, "Currency.NotInShop", string.Join(", ", notInShop)));

        if (!shopCurrencies.Intersect(accepted).Any() && !fallbackWorks)
            results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.ConfigurationPart.Currencies, "Currency.NobodyCanPay", string.Join(", ", shopCurrencies)));
        else if (notAccepted.Any() && !chargesFallback)
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, GoPayDefaults.AdminPath.ConfigurationPart.Currencies, "Currency.NotOffered", string.Join(", ", notAccepted)));

        if (results.All(result => result.Status == GoPayChecklistStatus.Ok))
            results.Insert(0, await ResultAsync(GoPayChecklistStatus.Ok, null, "Currency.Accepted", string.Join(", ", accepted)));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 30;

    #endregion
}
