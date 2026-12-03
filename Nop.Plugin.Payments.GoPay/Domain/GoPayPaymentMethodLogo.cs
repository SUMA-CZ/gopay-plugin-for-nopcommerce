namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents the logos of payment methods the merchant can show in checkout under the payment option. A code is what the
/// settings store, the name of the file Content/payment-logos/{code}.svg and the end of the resource name of its text
/// </summary>
public static class GoPayPaymentMethodLogo
{
    #region Constants

    public const string VISA = "visa";
    public const string MASTERCARD = "mastercard";
    public const string MAESTRO = "maestro";
    public const string APPLE_PAY = "apple-pay";
    public const string GOOGLE_PAY = "google-pay";
    public const string BANK_TRANSFER = "bank-transfer";

    #endregion

    #region Properties

    /// <summary>
    /// Gets the codes of all logos, in the order they are shown
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [VISA, MASTERCARD, MAESTRO, APPLE_PAY, GOOGLE_PAY, BANK_TRANSFER];

    /// <summary>
    /// Gets the codes of the logos shown until the merchant chooses: the card brands every GoPay account takes
    /// </summary>
    public static IReadOnlyList<string> Default { get; } = [VISA, MASTERCARD];

    /// <summary>
    /// Gets the start of the resource names of the texts of the logos; the code completes it
    /// </summary>
    public static string LocaleResourcePrefix => "Plugins.Payments.GoPay.PaymentMethodLogos.";

    #endregion

    #region Methods

    /// <summary>
    /// Get the known codes among the passed ones, each once and in the order of <see cref="All"/>
    /// </summary>
    /// <param name="codes">Codes, for example as posted or stored</param>
    /// <returns>Codes</returns>
    public static List<string> Normalize(IEnumerable<string> codes)
    {
        var known = (codes ?? Enumerable.Empty<string>()).Select(code => code?.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return All.Where(known.Contains).ToList();
    }

    /// <summary>
    /// Get the path of the file of a logo in the plugin directory
    /// </summary>
    /// <param name="code">Code of the logo</param>
    /// <returns>Path</returns>
    public static string GetPath(string code)
    {
        return $"Content/payment-logos/{code}.svg";
    }

    #endregion
}
