using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the customer details of a payment
/// </summary>
public class PaymentCustomer
{
    #region Properties

    /// <summary>
    /// Gets or sets the e-mail (required by GoPay)
    /// </summary>
    [JsonProperty(PropertyName = "email")]
    public string Email { get; set; }

    /// <summary>
    /// Gets or sets the first name
    /// </summary>
    [JsonProperty(PropertyName = "first_name")]
    public string FirstName { get; set; }

    /// <summary>
    /// Gets or sets the last name
    /// </summary>
    [JsonProperty(PropertyName = "last_name")]
    public string LastName { get; set; }

    /// <summary>
    /// Gets or sets the phone number in the international format
    /// </summary>
    [JsonProperty(PropertyName = "phone_number")]
    public string PhoneNumber { get; set; }

    /// <summary>
    /// Gets or sets the city
    /// </summary>
    [JsonProperty(PropertyName = "city")]
    public string City { get; set; }

    /// <summary>
    /// Gets or sets the street
    /// </summary>
    [JsonProperty(PropertyName = "street")]
    public string Street { get; set; }

    /// <summary>
    /// Gets or sets the postal code
    /// </summary>
    [JsonProperty(PropertyName = "postal_code")]
    public string PostalCode { get; set; }

    /// <summary>
    /// Gets or sets the country code (ISO 3166-1 alpha-3)
    /// </summary>
    [JsonProperty(PropertyName = "country_code")]
    public string CountryCode { get; set; }

    #endregion
}
