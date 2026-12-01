using System.Text;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// Answers of GoPay, kept in Api/Fixtures.
/// Recorded in the sandbox on 1 December 2026 by the sandbox tests (documentation release 5.2.0): "token" (form and claims),
/// "payment-created", "payment-canceled", "events-recorded-page-1" to "-3", "error-400" (negative amount), "error-400-currency",
/// "error-400-event-type", "error-400-scope" (a scope GoPay does not know, at the request for an access token),
/// "error-400-goid" and "error-404-goid" (a GoID that is not a number / that the credentials do not belong to), "error-401"
/// (wrong Client Secret), "error-401-token" (a call with an access token GoPay does not accept), "error-403-scope" (a call the
/// token has no scope for), "error-404" (unknown payment), "error-409" (cancelling a payment that is not CREATED).
/// In them the GoID and the Client ID are the documentation's examples, the payment identifier and the order number of the
/// payment are the ones the tests use, the payment secret and the access token are made up, and the contact data are the values sent.
/// Built from the documentation only, never seen in the sandbox: the "charge" of "payment-paid", "payment-charge-failed" and
/// "payment-unknown", the events of "events-page-1" and "-2" (the address of the next page has the recorded form),
/// "error-403", "error-409-create", "error-409-refund", "error-500", "refund-requested" and "refunds" (the documentation's
/// examples; "refunds" with a state and a field the documentation does not have), "token-two-scopes" and "assumed-403-token-scope" (the sandbox grants card:read,
/// so its answer to a scope it knows and does not grant is not known)
/// </summary>
public static class ApiFixtures
{
    public const string GO_ID = "8123456789";
    public const string CLIENT_ID = "1234567890";
    public const string CLIENT_SECRET = "cs_4f9a2b7e6d8c1a3e5b9d2f7c8a4e6b1d";
    public const string PAYMENT_ID = "300000001";
    public const string PAYMENT_SECRET = "ps_4d2f9a51b7e30c68a1c5e9f03b7d2e46";
    public const string TEST_URL = "https://gw.sandbox.gopay.com/gp-gw/api/4.0";
    public const string PRODUCTION_URL = "https://gate.gopay.com/gp-gw/api/4.0";

    /// <summary>
    /// Gets the folder of the recorded answers; the tests run in {test project}/bin/{configuration}/{framework}
    /// </summary>
    public static string Directory => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Api", "Fixtures"));

    /// <summary>
    /// Read a recorded answer
    /// </summary>
    /// <param name="name">File name without the extension</param>
    public static string Read(string name)
    {
        return File.ReadAllText(Path.Combine(Directory, $"{name}.json"));
    }

    /// <summary>
    /// Gets the access token of the recorded answer "token"
    /// </summary>
    public static string AccessToken => Newtonsoft.Json.Linq.JObject.Parse(Read("token")).Value<string>("access_token");

    /// <summary>
    /// Get credentials of the documentation's example account
    /// </summary>
    public static GoPayCredentials Credentials(bool isProduction = false, bool recordContent = false, string goId = GO_ID,
        string clientId = CLIENT_ID, string clientSecret = CLIENT_SECRET)
    {
        return new GoPayCredentials(isProduction, goId, clientId, clientSecret, recordContent);
    }

    /// <summary>
    /// Get the request of the documentation's example payment, limited to the fields the plugin sends
    /// </summary>
    public static PaymentCreateRequest PaymentRequest()
    {
        return new PaymentCreateRequest
        {
            Amount = 100,
            Currency = "CZK",
            OrderNumber = "2025010199",
            OrderDescription = "Test order",
            Customer = new PaymentCustomer
            {
                Email = "john.doe@example.com",
                FirstName = "John",
                LastName = "Doe",
                PhoneNumber = "+420123456789",
                City = "Testington",
                Street = "Example st. 10",
                PostalCode = "10000",
                CountryCode = "CZE"
            },
            Callback = new PaymentCallback
            {
                NotificationUrl = "https://example.com/notify",
                ReturnUrl = "https://example.com/return"
            }
        };
    }

    /// <summary>
    /// Build a text that has the form of a JWT with the passed claims
    /// </summary>
    /// <param name="claims">Claims as JSON</param>
    public static string Jwt(string claims)
    {
        static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        return $"{Encode("{\"typ\":\"JWT\",\"alg\":\"RS256\"}")}.{Encode(claims)}.c2lnbmF0dXJl";
    }
}
