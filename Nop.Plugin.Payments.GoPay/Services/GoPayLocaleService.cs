using System.Reflection;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Localization;
using Nop.Data;
using Nop.Services.Localization;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for the texts of the plugin. The texts are the files Localization/{language}/{area}.json,
/// built into the assembly; all files of a language are merged. English is the base, Czech is used for Czech languages
/// </summary>
public class GoPayLocaleService
{
    #region Fields

    private readonly ILanguageService _languageService;
    private readonly ILocalizationService _localizationService;
    private readonly IRepository<LocaleStringResource> _localeStringResourceRepository;
    private readonly IStoreService _storeService;

    private static readonly string _resourcePrefix = "Localization/";
    private static readonly string _englishLanguageCode = "en";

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
    /// <returns>Language code, area and resource name of each file</returns>
    private static IList<(string LanguageCode, string Area, string ResourceName)> GetFiles()
    {
        return typeof(GoPayLocaleService).Assembly.GetManifestResourceNames()
            .Select(name => (Name: name, Path: name.Replace('\\', '/')))
            .Where(file => file.Path.StartsWith(_resourcePrefix, StringComparison.Ordinal) && file.Path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .Select(file => (Name: file.Name, Parts: file.Path[_resourcePrefix.Length..^".json".Length].Split('/')))
            .Where(file => file.Parts.Length == 2)
            .Select(file => (file.Parts[0], file.Parts[1], file.Name))
            .ToList();
    }

    /// <summary>
    /// Read one text file
    /// </summary>
    /// <param name="assembly">Assembly</param>
    /// <param name="resourceName">Resource name of the file</param>
    /// <returns>Texts by resource name</returns>
    private static Dictionary<string, string> ReadFile(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Text file '{resourceName}' not found in the plugin assembly");
        using var reader = new StreamReader(stream);

        //a resource name used twice in one file is an error, not a silent overwrite
        var json = JObject.Parse(reader.ReadToEnd(), new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        var resources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in json.Properties())
        {
            if (property.Value.Type != JTokenType.String)
                throw new InvalidOperationException($"Text file '{resourceName}': the value of '{property.Name}' is not a text");

            if (!property.Name.StartsWith($"{GoPayDefaults.LocaleResourcePrefix}.", StringComparison.Ordinal) &&
                !property.Name.StartsWith($"{GoPayDefaults.EnumLocaleResourcePrefix}.", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Text file '{resourceName}': '{property.Name}' does not start with " +
                    $"'{GoPayDefaults.LocaleResourcePrefix}.' or '{GoPayDefaults.EnumLocaleResourcePrefix}.'");
            }

            if (!resources.TryAdd(property.Name, property.Value.Value<string>()))
                throw new InvalidOperationException($"Text file '{resourceName}': '{property.Name}' is there more than once");
        }

        return resources;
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
    /// Get the areas (text files) of a language
    /// </summary>
    /// <param name="languageCode">Language code</param>
    /// <returns>Area names</returns>
    public static IList<string> GetAreas(string languageCode)
    {
        return GetFiles().Where(file => file.LanguageCode == languageCode).Select(file => file.Area).OrderBy(area => area).ToList();
    }

    /// <summary>
    /// Load the texts of one area of a language
    /// </summary>
    /// <param name="languageCode">Language code</param>
    /// <param name="area">Area name</param>
    /// <returns>Texts by resource name</returns>
    public static IDictionary<string, string> LoadResources(string languageCode, string area)
    {
        var file = GetFiles().FirstOrDefault(file => file.LanguageCode == languageCode && file.Area == area);
        if (file.ResourceName is null)
            throw new InvalidOperationException($"Text file 'Localization/{languageCode}/{area}.json' not found in the plugin assembly");

        return ReadFile(typeof(GoPayLocaleService).Assembly, file.ResourceName);
    }

    /// <summary>
    /// Load all the texts of a language, merged from its areas. A resource name present in two areas is an error
    /// </summary>
    /// <param name="languageCode">Language code</param>
    /// <returns>Texts by resource name</returns>
    public static IDictionary<string, string> LoadResources(string languageCode)
    {
        var resources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var area in GetAreas(languageCode))
        {
            foreach (var (name, value) in LoadResources(languageCode, area))
            {
                if (!resources.TryAdd(name, value))
                    throw new InvalidOperationException($"Texts of '{languageCode}': '{name}' is in more than one file");
            }
        }

        return resources;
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
        var languageId = (await _storeService.GetStoreByIdAsync(storeId))?.DefaultLanguageId ?? 0;
        var languages = await _languageService.GetAllLanguagesAsync(storeId: storeId);
        if (languages.All(language => language.Id != languageId))
            languageId = languages.FirstOrDefault()?.Id ?? 0;

        var text = await _localizationService.GetResourceAsync(resourceName, languageId, false, resourceName);

        return arguments is { Length: > 0 } ? string.Format(text, arguments) : text;
    }

    /// <summary>
    /// Add the texts when the plugin is installed: English to every language of the shop, Czech to the Czech languages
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

            var missingResources = GetResourcesFor(language)
                .Where(resource => !existingNames.Contains(resource.Key))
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
    }

    #endregion
}
