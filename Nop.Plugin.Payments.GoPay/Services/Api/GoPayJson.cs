using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the one way JSON is written for GoPay and read from it: fields that are not known are ignored,
/// values are kept as GoPay wrote them
/// </summary>
internal static class GoPayJson
{
    #region Utilities

    /// <summary>
    /// Create the serializer
    /// </summary>
    /// <param name="tolerant">Whether a value of an unexpected kind is skipped instead of failing the whole answer</param>
    /// <returns>Serializer</returns>
    private static JsonSerializer CreateSerializer(bool tolerant = false)
    {
        var settings = new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Ignore,
            MissingMemberHandling = MissingMemberHandling.Ignore,
            DateTimeZoneHandling = DateTimeZoneHandling.Utc
        };
        if (tolerant)
            settings.Error = (_, args) => args.ErrorContext.Handled = true;

        return JsonSerializer.Create(settings);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Write an object as JSON; properties without a value are left out
    /// </summary>
    /// <param name="value">Object</param>
    /// <returns>JSON</returns>
    public static string Serialize(object value)
    {
        using var writer = new StringWriter();
        CreateSerializer().Serialize(writer, value);

        return writer.ToString();
    }

    /// <summary>
    /// Read JSON without changing any value: a text that looks like a date stays a text
    /// </summary>
    /// <param name="content">Content</param>
    /// <param name="token">JSON; null when the content is not one JSON value</param>
    /// <returns>Whether the content is JSON</returns>
    public static bool TryParse(string content, out JToken token)
    {
        token = null;
        if (string.IsNullOrWhiteSpace(content))
            return false;

        try
        {
            using var reader = new JsonTextReader(new StringReader(content))
            {
                DateParseHandling = DateParseHandling.None,
                FloatParseHandling = FloatParseHandling.Decimal
            };
            var parsed = JToken.ReadFrom(reader);

            //anything after the value means the content is not JSON as a whole
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment)
                    return false;
            }

            token = parsed;

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Read an object from JSON
    /// </summary>
    /// <typeparam name="T">Type of the object</typeparam>
    /// <param name="token">JSON</param>
    /// <param name="tolerant">Whether a value of an unexpected kind is skipped instead of failing</param>
    /// <returns>Object</returns>
    /// <exception cref="JsonException">The JSON does not fit the type</exception>
    public static T ToObject<T>(JToken token, bool tolerant = false)
    {
        return token.ToObject<T>(CreateSerializer(tolerant));
    }

    /// <summary>
    /// Get a value of a JSON object as text
    /// </summary>
    /// <param name="token">JSON</param>
    /// <param name="name">Name of the property</param>
    /// <returns>Text; null when the JSON is not an object or the property has no plain value</returns>
    public static string GetString(JToken token, string name)
    {
        var value = ((token as JObject)?[name] as JValue)?.Value;

        return value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    #endregion
}
