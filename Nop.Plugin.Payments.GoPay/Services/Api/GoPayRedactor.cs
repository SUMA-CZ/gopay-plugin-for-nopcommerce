using System.Globalization;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the one place where secrets are removed and customer contact data are masked before anything is recorded.
/// Redacting a redacted content changes nothing
/// </summary>
public static class GoPayRedactor
{
    #region Constants

    /// <summary>
    /// What is left of a masked value after its first character (or before the last two of a phone number)
    /// </summary>
    private const string MASK = "***";

    /// <summary>
    /// What a secret is replaced with
    /// </summary>
    private const string REMOVED = "[removed]";

    /// <summary>
    /// Names of the fields whose value is a secret
    /// </summary>
    private const string SECRET_NAMES = "client_secret|access_token|payment_secret";

    /// <summary>
    /// Names of the headers whose value is a secret
    /// </summary>
    private const string SECRET_HEADERS = "Authorization|Proxy-Authorization|Cookie|Set-Cookie";

    /// <summary>
    /// Names of the fields that hold customer contact data
    /// </summary>
    private const string CONTACT_NAMES = "email|phone_number|first_name|last_name|city|street|postal_code";

    /// <summary>
    /// What is recorded in place of a content that could not be redacted
    /// </summary>
    private const string NOT_REDACTED = "[not recorded: the content could not be redacted]";

    private const string EMAIL_NAME = "email";
    private const string PHONE_NAME = "phone_number";
    private const RegexOptions OPTIONS = RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    #endregion

    #region Fields

    //a content that takes longer than this to redact is not recorded at all
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(2);

    private static readonly Regex _contactJsonRegex = new($"\"(?<name>{CONTACT_NAMES})\"(?<separator>\\s*:\\s*)\"(?<value>(?:[^\"\\\\]|\\\\.)*)\"?", OPTIONS, _timeout);
    private static readonly Regex _contactPairRegex = new($"(?<![\\w-])(?<name>{CONTACT_NAMES})=(?<value>[^&\\s\"']*)", OPTIONS, _timeout);
    private static readonly Regex _emailRegex = new(@"(?<![A-Z0-9._%+-])[A-Z0-9._%+-]+@[A-Z0-9-]+(?:\.[A-Z0-9-]+)+", OPTIONS, _timeout);
    private static readonly Regex _emptyLineRegex = new(@"\r?\n\r?\n", RegexOptions.Compiled | RegexOptions.CultureInvariant, _timeout);
    private static readonly Regex _headerRegex = new($@"^(?<name>[ \t]*(?:{SECRET_HEADERS})[ \t]*:[ \t]*)(?<scheme>(?:Basic|Bearer)[ \t]+)?[^\r\n]*", OPTIONS | RegexOptions.Multiline, _timeout);
    private static readonly Regex _phoneRegex = new(@"(?<![\w.+])\+\d{8,15}(?!\d)", OPTIONS, _timeout);
    private static readonly Regex _schemeRegex = new(@"\b(?<scheme>Bearer|Basic)[ \t]+(?=\S*[0-9=])[A-Z0-9._~+/=-]{16,}", OPTIONS, _timeout);
    private static readonly Regex _secretJsonRegex = new($"\"(?<name>{SECRET_NAMES})\"(?<separator>\\s*:\\s*)(?:\"(?:[^\"\\\\]|\\\\.)*\"?|[^,}}\\]\\s]+)", OPTIONS, _timeout);
    private static readonly Regex _secretPairRegex = new($"(?<![\\w-])(?<name>{SECRET_NAMES})=[^&\\s\"']*", OPTIONS, _timeout);
    private static readonly string[] _contactNames = CONTACT_NAMES.Split('|');
    private static readonly string[] _secretNames = $"{SECRET_NAMES}|{SECRET_HEADERS}".Split('|');

    //a JWT; a Client Secret or a payment secret wherever it stands. The documentation gives "cs_" and "ps_" with 32 characters;
    //the Client Secret of a sandbox account has "cs_" and 8
    private static readonly Regex _tokenRegex = new(@"\beyJ[A-Z0-9_-]{5,}\.[A-Z0-9_-]+\.[A-Z0-9_-]*|\b(?:cs|ps)_[A-Z0-9]{8,}", OPTIONS, _timeout);

    #endregion

    #region Utilities

    /// <summary>
    /// Mask a value: its first character stays
    /// </summary>
    /// <param name="value">Value</param>
    /// <returns>Masked value</returns>
    private static string MaskText(string value)
    {
        if (string.IsNullOrEmpty(value) || value.EndsWith(MASK, StringComparison.Ordinal))
            return value;

        return $"{value[0]}{MASK}";
    }

    /// <summary>
    /// Mask an e-mail: the first character of the name and of the domain stay
    /// </summary>
    /// <param name="value">E-mail</param>
    /// <returns>Masked e-mail</returns>
    private static string MaskEmail(string value)
    {
        if (string.IsNullOrEmpty(value))
            return value;

        var at = value.LastIndexOf('@');

        return at < 0 ? MaskText(value) : $"{MaskText(value[..at])}@{MaskText(value[(at + 1)..])}";
    }

    /// <summary>
    /// Mask a phone number: its last two characters stay
    /// </summary>
    /// <param name="value">Phone number</param>
    /// <returns>Masked phone number</returns>
    private static string MaskPhone(string value)
    {
        if (string.IsNullOrEmpty(value) || value.StartsWith(MASK, StringComparison.Ordinal))
            return value;

        return value.Length > 2 ? $"{MASK}{value[^2..]}" : MASK;
    }

    /// <summary>
    /// Mask the value of a contact field
    /// </summary>
    /// <param name="name">Name of the field</param>
    /// <param name="value">Value</param>
    /// <returns>Masked value</returns>
    private static string MaskContact(string name, string value)
    {
        if (name.Equals(EMAIL_NAME, StringComparison.OrdinalIgnoreCase))
            return MaskEmail(value);

        if (name.Equals(PHONE_NAME, StringComparison.OrdinalIgnoreCase))
            return MaskPhone(value);

        return MaskText(value);
    }

    /// <summary>
    /// Mask the value of a contact field of a form-encoded content
    /// </summary>
    /// <param name="name">Name of the field</param>
    /// <param name="value">Encoded value</param>
    /// <returns>Masked value, encoded</returns>
    private static string MaskEncodedContact(string name, string value)
    {
        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            decoded = value;
        }

        return Uri.EscapeDataString(MaskContact(name, decoded) ?? string.Empty);
    }

    /// <summary>
    /// Mask the customer contact data in a text
    /// </summary>
    /// <param name="text">Text</param>
    /// <returns>Text with the contact data masked</returns>
    private static string MaskContacts(string text)
    {
        text = _contactJsonRegex.Replace(text, match =>
            $"\"{match.Groups["name"].Value}\"{match.Groups["separator"].Value}\"{MaskContact(match.Groups["name"].Value, match.Groups["value"].Value)}\"");
        text = _contactPairRegex.Replace(text, match =>
            $"{match.Groups["name"].Value}={MaskEncodedContact(match.Groups["name"].Value, match.Groups["value"].Value)}");
        text = _emailRegex.Replace(text, match => MaskEmail(match.Value));
        text = _phoneRegex.Replace(text, match => MaskPhone(match.Value));

        return text;
    }

    /// <summary>
    /// Redact a JSON value in place
    /// </summary>
    /// <param name="token">JSON</param>
    private static void RedactJson(JToken token)
    {
        switch (token)
        {
            case JObject json:
                foreach (var property in json.Properties().ToList())
                {
                    if (property.Value.Type == JTokenType.Null)
                        continue;

                    if (_secretNames.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                        property.Value = REMOVED;
                    else if (_contactNames.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                        property.Value = property.Value is JValue value
                            ? MaskContact(property.Name, Convert.ToString(value.Value, CultureInfo.InvariantCulture))
                            : MASK;
                    else
                        RedactJson(property.Value);
                }

                break;

            case JArray array:
                foreach (var item in array)
                    RedactJson(item);

                break;

            case JValue { Type: JTokenType.String } value:
                value.Value = RedactText((string)value.Value);

                break;
        }
    }

    /// <summary>
    /// Redact a content that is JSON as a whole
    /// </summary>
    /// <param name="content">Content</param>
    /// <param name="redacted">Redacted JSON</param>
    /// <returns>Whether the content is JSON</returns>
    private static bool TryRedactJson(string content, out string redacted)
    {
        redacted = null;
        if (!GoPayJson.TryParse(content, out var token))
            return false;

        RedactJson(token);
        redacted = token.ToString(Formatting.None);

        return true;
    }

    /// <summary>
    /// Remove the secrets from a text
    /// </summary>
    /// <param name="text">Text</param>
    /// <returns>Text without secrets</returns>
    private static string RemoveSecretsFromText(string text)
    {
        text = _headerRegex.Replace(text, match => $"{match.Groups["name"].Value}{match.Groups["scheme"].Value}{REMOVED}");
        text = _secretJsonRegex.Replace(text, match => $"\"{match.Groups["name"].Value}\"{match.Groups["separator"].Value}\"{REMOVED}\"");
        text = _secretPairRegex.Replace(text, match => $"{match.Groups["name"].Value}={REMOVED}");
        text = _schemeRegex.Replace(text, match => $"{match.Groups["scheme"].Value} {REMOVED}");
        text = _tokenRegex.Replace(text, REMOVED);

        return text;
    }

    /// <summary>
    /// Redact a content that is not JSON: headers, a form-encoded body, a broken JSON or any other text
    /// </summary>
    /// <param name="text">Text</param>
    /// <returns>Redacted text</returns>
    private static string RedactText(string text)
    {
        return string.IsNullOrEmpty(text) ? text : MaskContacts(RemoveSecretsFromText(text));
    }

    #endregion

    #region Methods

    /// <summary>
    /// Remove the secrets (Authorization header, client_secret, access_token, payment_secret) and mask the customer
    /// contact data (e-mail, phone, name, address) in the content of a request or of an answer
    /// </summary>
    /// <param name="content">Content: JSON, a form-encoded body or request headers; also headers, an empty line and a body</param>
    /// <returns>Content that is safe to store and to show</returns>
    public static string Redact(string content)
    {
        if (string.IsNullOrEmpty(content))
            return content;

        try
        {
            if (TryRedactJson(content, out var redacted))
                return redacted;

            //headers, an empty line and a body that is JSON
            var emptyLine = _emptyLineRegex.Match(content);
            if (emptyLine.Success && TryRedactJson(content[(emptyLine.Index + emptyLine.Length)..], out var body))
                return $"{RedactText(content[..emptyLine.Index])}{emptyLine.Value}{body}";

            return RedactText(content);
        }
        catch (RegexMatchTimeoutException)
        {
            return NOT_REDACTED;
        }
    }

    /// <summary>
    /// Remove the secrets from a text that is shown to the merchant or written to a log (an error message, GoPay's own words).
    /// Customer contact data are left as they are
    /// </summary>
    /// <param name="text">Text</param>
    /// <returns>Text without secrets</returns>
    public static string RemoveSecrets(string text)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        try
        {
            return RemoveSecretsFromText(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return NOT_REDACTED;
        }
    }

    #endregion
}
