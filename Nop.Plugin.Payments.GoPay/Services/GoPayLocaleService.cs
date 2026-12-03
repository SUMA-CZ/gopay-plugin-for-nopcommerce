using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Localization;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Localization;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for the texts of the plugin. The texts are the files Localization/en.json and Localization/cs.json,
/// built into the assembly. English is the base, Czech is used for Czech languages
/// </summary>
public class GoPayLocaleService
{
    #region Fields

    private readonly ILanguageService _languageService;
    private readonly ILocalizationService _localizationService;
    private readonly IRepository<LocaleStringResource> _localeStringResourceRepository;
    private readonly IStoreService _storeService;

    private static readonly string _resourcePrefix = "Localization/";
    private static readonly string _fileExtension = ".json";
    private static readonly string _englishLanguageCode = "en";
    private static readonly Lazy<IDictionary<string, string>> _englishTexts = new(() => LoadResources(_englishLanguageCode));

    #endregion

    #region Ctor

    public GoPayLocaleService(ILanguageService languageService,
        ILocalizationService localizationService,
        IRepository<LocaleStringResource> localeStringResourceRepository,
        IStoreService storeService)
    {
        _languageService = languageService;
        _localizationService = localizationService;
        _localeStringResourceRepository = localeStringResourceRepository;
        _storeService = storeService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get the text files built into the assembly
    /// </summary>
    /// <returns>Language code and resource name of each file</returns>
    private static IList<(string LanguageCode, string ResourceName)> GetFiles()
    {
        return typeof(GoPayLocaleService).Assembly.GetManifestResourceNames()
            .Select(name => (Name: name, Path: name.Replace('\\', '/')))
            .Where(file => file.Path.StartsWith(_resourcePrefix, StringComparison.Ordinal) && file.Path.EndsWith(_fileExtension, StringComparison.OrdinalIgnoreCase))
            .Select(file => (LanguageCode: file.Path[_resourcePrefix.Length..^_fileExtension.Length], ResourceName: file.Name))
            .Where(file => !file.LanguageCode.Contains('/'))
            .ToList();
    }

    /// <summary>
    /// Get a value indicating whether a resource name may be in a text file: a text of the plugin, of one of its
    /// enumerations, or the name nopCommerce shows the plugin under
    /// </summary>
    /// <param name="resourceName">Resource name</param>
    /// <returns>True when the name belongs to the plugin</returns>
    private static bool IsPluginResourceName(string resourceName)
    {
        return resourceName.StartsWith($"{GoPayDefaults.LocaleResourcePrefix}.", StringComparison.Ordinal) ||
            resourceName.StartsWith($"{GoPayDefaults.EnumLocaleResourcePrefix}.", StringComparison.Ordinal) ||
            resourceName.Equals(GoPayDefaults.FriendlyNameLocaleResource, StringComparison.Ordinal);
    }

    /// <summary>
    /// Get the texts for a language of the shop: the Czech ones for a Czech language, the English ones otherwise
    /// </summary>
    /// <param name="language">Language</param>
    /// <returns>Texts by resource name</returns>
    private static IDictionary<string, string> GetResourcesFor(Language language)
    {
        var resources = LoadResources(_englishLanguageCode);
        if (!string.Equals(language.UniqueSeoCode, GoPayDefaults.CzechLanguageCode, StringComparison.OrdinalIgnoreCase))
            return resources;

        //a text missing in Czech stays English
        foreach (var (name, value) in LoadResources(GoPayDefaults.CzechLanguageCode))
            resources[name] = value;

        return resources;
    }

    /// <summary>
    /// Put values into the placeholders of a text
    /// </summary>
    /// <param name="text">Text</param>
    /// <param name="arguments">Values for the {0}, {1}... placeholders of the text</param>
    /// <param name="formatted">Text with the values</param>
    /// <returns>False when the text cannot be used: a merchant can write a placeholder wrongly</returns>
    private static bool TryFormat(string text, object[] arguments, out string formatted)
    {
        try
        {
            formatted = arguments is { Length: > 0 } ? string.Format(text, arguments) : text;

            return true;
        }
        catch (FormatException)
        {
            formatted = null;

            return false;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get the codes of the languages the plugin has texts for
    /// </summary>
    /// <returns>Language codes</returns>
    public static IList<string> GetLanguageCodes()
    {
        return GetFiles().Select(file => file.LanguageCode).Distinct().OrderBy(code => code).ToList();
    }

    /// <summary>
    /// Load the texts of a language from its file Localization/{language code}.json
    /// </summary>
    /// <param name="languageCode">Language code</param>
    /// <returns>Texts by resource name, in the order of the file</returns>
    public static IDictionary<string, string> LoadResources(string languageCode)
    {
        var file = GetFiles().FirstOrDefault(file => file.LanguageCode == languageCode);
        if (file.ResourceName is null)
            throw new InvalidOperationException($"Text file 'Localization/{languageCode}{_fileExtension}' not found in the plugin assembly");

        using var stream = typeof(GoPayLocaleService).Assembly.GetManifestResourceStream(file.ResourceName)
            ?? throw new InvalidOperationException($"Text file '{file.ResourceName}' not found in the plugin assembly");
        using var reader = new StreamReader(stream);

        //a resource name used twice is an error, not a silent overwrite
        var json = JObject.Parse(reader.ReadToEnd(), new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        var resources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in json.Properties())
        {
            if (property.Value.Type != JTokenType.String)
                throw new InvalidOperationException($"Text file '{file.ResourceName}': the value of '{property.Name}' is not a text");

            if (!IsPluginResourceName(property.Name))
            {
                throw new InvalidOperationException($"Text file '{file.ResourceName}': '{property.Name}' is not '{GoPayDefaults.FriendlyNameLocaleResource}' " +
                    $"and does not start with '{GoPayDefaults.LocaleResourcePrefix}.' or '{GoPayDefaults.EnumLocaleResourcePrefix}.'");
            }

            if (!resources.TryAdd(property.Name, property.Value.Value<string>()))
                throw new InvalidOperationException($"Text file '{file.ResourceName}': '{property.Name}' is there more than once");
        }

        return resources;
    }

    /// <summary>
    /// Get the language the merchant of a store is written to: the default language of the store,
    /// otherwise the first language of the store
    /// </summary>
    /// <param name="storeId">Store identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the language identifier; 0 when the shop has no language
    /// </returns>
    public virtual async Task<int> GetMerchantLanguageIdAsync(int storeId)
    {
        var languageId = (await _storeService.GetStoreByIdAsync(storeId))?.DefaultLanguageId ?? 0;
        var languages = await _languageService.GetAllLanguagesAsync(storeId: storeId);
        if (languages.All(language => language.Id != languageId))
            languageId = languages.FirstOrDefault()?.Id ?? 0;

        return languageId;
    }

    /// <summary>
    /// Get a text in a language. The built-in English text stands in for one the language does not have (it was added to the shop
    /// after the plugin) and for one that cannot be used (a placeholder the merchant wrote wrongly): a text must never be
    /// the reason why an order is not marked as paid
    /// </summary>
    /// <param name="resourceName">Resource name</param>
    /// <param name="languageId">Language identifier</param>
    /// <param name="arguments">Values for the {0}, {1}... placeholders of the text</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text; the resource name when the plugin has no such text
    /// </returns>
    public virtual async Task<string> GetTextAsync(string resourceName, int languageId, params object[] arguments)
    {
        var text = await _localizationService.GetResourceAsync(resourceName, languageId, false, string.Empty, true);
        if (!string.IsNullOrWhiteSpace(text) && TryFormat(text, arguments, out var formatted))
            return formatted;

        return _englishTexts.Value.TryGetValue(resourceName, out var englishText) && TryFormat(englishText, arguments, out formatted)
            ? formatted
            : resourceName;
    }

    /// <summary>
    /// Get a text meant for the merchant (an order note, an alert, a system log entry). Such a text is written
    /// in the default language of the store it concerns, never in the language of the customer whose request triggered it
    /// </summary>
    /// <param name="resourceName">Resource name</param>
    /// <param name="storeId">Identifier of the store the text concerns (the order's store)</param>
    /// <param name="arguments">Values for the {0}, {1}... placeholders of the text</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    public virtual async Task<string> GetMerchantTextAsync(string resourceName, int storeId, params object[] arguments)
    {
        return await GetTextAsync(resourceName, await GetMerchantLanguageIdAsync(storeId), arguments);
    }

    /// <summary>
    /// Get the name of the environment a payment was created in, for a text meant for the merchant
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the name of the environment
    /// </returns>
    public virtual async Task<string> GetEnvironmentNameAsync(GoPayPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);

        return await GetMerchantTextAsync(payment.IsProduction
            ? "Plugins.Payments.GoPay.Sync.Environment.Production"
            : "Plugins.Payments.GoPay.Sync.Environment.Test", payment.StoreId);
    }

    /// <summary>
    /// Add the texts when the plugin is installed: English to every language of the shop, Czech to the Czech languages.
    /// Among them is the name nopCommerce shows the payment option under (<see cref="GoPayDefaults.FriendlyNameLocaleResource"/>),
    /// which the merchant changes per language in the "Edit" window of the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task InstallAsync()
    {
        foreach (var language in await _languageService.GetAllLanguagesAsync(true))
            await _localizationService.AddOrUpdateLocaleResourceAsync(GetResourcesFor(language), language.Id);
    }

    /// <summary>
    /// Add the texts the shop does not have yet. A text that exists is never changed, so what the merchant edited stays.
    /// Used when the plugin is updated
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task AddMissingAsync()
    {
        var prefix = $"{GoPayDefaults.LocaleResourcePrefix}.".ToLowerInvariant();
        var enumPrefix = $"{GoPayDefaults.EnumLocaleResourcePrefix}.".ToLowerInvariant();

        foreach (var language in await _languageService.GetAllLanguagesAsync(true))
        {
            var existingNames = (await _localeStringResourceRepository.Table
                .Where(resource => resource.LanguageId == language.Id &&
                    (resource.ResourceName.ToLower().StartsWith(prefix) || resource.ResourceName.ToLower().StartsWith(enumPrefix)))
                .Select(resource => resource.ResourceName)
                .ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            //the name of the payment option is written at installation only: without it nopCommerce shows the name
            //of plugin.json, and that is how the merchant removes a name in the "Edit" window of the plugin
            var missingResources = GetResourcesFor(language)
                .Where(resource => !existingNames.Contains(resource.Key) &&
                    !resource.Key.Equals(GoPayDefaults.FriendlyNameLocaleResource, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(resource => resource.Key, resource => resource.Value);

            //nothing exists under these names, so this call only inserts
            if (missingResources.Any())
                await _localizationService.AddOrUpdateLocaleResourceAsync(missingResources, language.Id);
        }
    }

    /// <summary>
    /// Delete the texts of the plugin from every language when the plugin is uninstalled
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task UninstallAsync()
    {
        await _localizationService.DeleteLocaleResourcesAsync($"{GoPayDefaults.LocaleResourcePrefix}.");
        await _localizationService.DeleteLocaleResourcesAsync($"{GoPayDefaults.EnumLocaleResourcePrefix}.");

        //nopCommerce keeps the localized name of a plugin when the plugin is uninstalled; this one came with the plugin
        await _localizationService.DeleteLocaleResourceAsync(GoPayDefaults.FriendlyNameLocaleResource);
    }

    #endregion
}
