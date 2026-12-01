using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using Nop.Plugin.Payments.GoPay.Tests.Api;

namespace Nop.Plugin.Payments.GoPay.Tests.EndToEnd;

/// <summary>
/// Stands in for GoPay's server behind the HttpClient of the real GoPay client. Every answer is a recorded answer of
/// Api/Fixtures, in which the values GoPay takes over from the request (payment identifier, order number, amount, currency,
/// customer) are put in place of the recorded ones. The test says what happens at GoPay: a payment is paid, declined, cancelled
/// </summary>
public class FakeGoPay : HttpMessageHandler
{
    private readonly List<Payment> _payments = new();
    private readonly List<JObject> _events = new();
    private int _lastEventNumber;

    /// <summary>
    /// Gets the requests the shop sent, oldest first
    /// </summary>
    public List<(string Method, string Path, string Body)> Requests { get; } = new();

    /// <summary>
    /// Gets the payments the shop created, oldest first
    /// </summary>
    public IReadOnlyList<Payment> Payments => _payments;

    /// <summary>
    /// Gets or sets a value indicating whether GoPay rejects the credentials: the request for an access token is answered 401
    /// </summary>
    public bool RejectCredentials { get; set; }

    /// <summary>
    /// Gets the requests that created a payment
    /// </summary>
    public IList<JObject> CreateRequests => Requests
        .Where(request => request.Method == "POST" && request.Path.EndsWith("/payments", StringComparison.Ordinal))
        .Select(request => JObject.Parse(request.Body))
        .ToList();

    /// <summary>
    /// Get the number of status requests sent for a payment
    /// </summary>
    public int CountStatusRequests(string paymentId)
    {
        return Requests.Count(request => request.Method == "GET" && request.Path.EndsWith($"/payments/{paymentId}", StringComparison.Ordinal));
    }

    #region What happens at GoPay

    /// <summary>
    /// The customer paid the payment on the gateway
    /// </summary>
    public void Pay(string paymentId)
    {
        SetState(paymentId, GoPayDefaults.PaymentState.PAID, "payment-paid", GoPayDefaults.EventType.PAYMENTS_PAID);
    }

    /// <summary>
    /// The attempt to pay was declined: the payment is cancelled with a failed charge
    /// </summary>
    public void Decline(string paymentId)
    {
        SetState(paymentId, GoPayDefaults.PaymentState.CANCELED, "payment-charge-failed", GoPayDefaults.EventType.PAYMENTS_CANCELED);
    }

    /// <summary>
    /// The customer gave the payment up
    /// </summary>
    public void Cancel(string paymentId)
    {
        SetState(paymentId, GoPayDefaults.PaymentState.CANCELED, "payment-canceled", GoPayDefaults.EventType.PAYMENTS_CANCELED);
    }

    /// <summary>
    /// GoPay forgets a payment: its status request is answered 404 from now on
    /// </summary>
    public void Forget(string paymentId)
    {
        _payments.RemoveAll(payment => payment.Id == paymentId);
    }

    /// <summary>
    /// GoPay settles a requested refund: the payment becomes refunded, in part or in full, and the event log gets the event
    /// </summary>
    public void SettleRefund(string paymentId, string refundId, bool succeeded = true)
    {
        var payment = _payments.Single(payment => payment.Id == paymentId);
        var refund = payment.Refunds.Single(refund => refund.Value<string>("id") == refundId);
        refund["state"] = succeeded ? GoPayDefaults.RefundState.SUCCESS : GoPayDefaults.RefundState.FAILED;
        refund["updated_at"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

        var refunded = payment.Refunds.Where(item => item.Value<string>("state") == GoPayDefaults.RefundState.SUCCESS).Sum(item => item.Value<long>("amount"));
        var state = refunded <= 0 ? payment.State
            : refunded >= payment.Amount ? GoPayDefaults.PaymentState.REFUNDED : GoPayDefaults.PaymentState.PARTIALLY_REFUNDED;
        SetState(paymentId, state, payment.Fixture, succeeded ? GoPayDefaults.EventType.REFUNDS_SUCCEEDED : GoPayDefaults.EventType.REFUNDS_FAILED, refundId);
    }

    private void SetState(string paymentId, string state, string fixture, string eventType, string refundId = null)
    {
        var payment = _payments.Single(payment => payment.Id == paymentId);
        payment.State = state;
        payment.Fixture = fixture;

        //an event of the event log, in the form of the recorded ones
        var item = (JObject)JObject.Parse(ApiFixtures.Read("events-recorded-page-1"))["items"][0].DeepClone();
        item["id"] = $"01M8S2GSCM9XSB28SWD3KB{++_lastEventNumber:D4}";
        item["type"] = eventType;
        item["occurred_at"] = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
        item["data"] = new JObject { ["payment_id"] = paymentId };
        if (refundId is not null)
            item["data"]["refund_id"] = refundId;
        _events.Add(item);
    }

    #endregion

    #region Answers

    private static HttpResponseMessage Answer(HttpStatusCode statusCode, string json)
    {
        return new HttpResponseMessage(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private HttpResponseMessage CreatePayment(string body)
    {
        var request = JObject.Parse(body);
        var payment = new Payment
        {
            Id = (3000000001 + _payments.Count).ToString(),
            OrderNumber = request.Value<string>("order_number"),
            Amount = request.Value<long>("amount"),
            Currency = request.Value<string>("currency"),
            Customer = request["customer"] as JObject,
            State = GoPayDefaults.PaymentState.CREATED,
            Fixture = "payment-created"
        };
        payment.GatewayUrl = $"{JObject.Parse(ApiFixtures.Read("payment-created")).Value<string>("gw_url")}{payment.Id}";
        _payments.Add(payment);

        return Answer(HttpStatusCode.Created, GetPaymentJson(payment));
    }

    private static string GetPaymentJson(Payment payment)
    {
        var json = JObject.Parse(ApiFixtures.Read(payment.Fixture));
        json["id"] = payment.Id;
        json["order_number"] = payment.OrderNumber;
        json["state"] = payment.State;
        json["amount"] = payment.Amount;
        json["currency"] = payment.Currency;
        json["gw_url"] = payment.GatewayUrl;
        if (payment.Customer is not null)
            json["customer"] = payment.Customer.DeepClone();

        return json.ToString();
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var method = request.Method.Method;
        var path = request.RequestUri.AbsolutePath;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((method, path, body));

        if (path.EndsWith("/oauth2/token", StringComparison.Ordinal))
        {
            return RejectCredentials
                ? Answer(HttpStatusCode.Unauthorized, ApiFixtures.Read("error-401"))
                : Answer(HttpStatusCode.OK, ApiFixtures.Read("token"));
        }

        if (RejectCredentials)
            return Answer(HttpStatusCode.Unauthorized, ApiFixtures.Read("error-401-token"));

        if (method == "POST" && path.EndsWith("/payments", StringComparison.Ordinal))
            return CreatePayment(body);

        if (path.EndsWith("/refunds", StringComparison.Ordinal))
        {
            var refunded = _payments.FirstOrDefault(payment => path.EndsWith($"/payments/{payment.Id}/refunds", StringComparison.Ordinal));
            if (refunded is null)
                return Answer(HttpStatusCode.NotFound, ApiFixtures.Read("error-404"));

            if (method == "GET")
                return Answer(HttpStatusCode.OK, new JArray(refunded.Refunds.Select(refund => refund.DeepClone())).ToString());

            //GoPay only accepts the request; the test settles it
            var refund = JObject.Parse(ApiFixtures.Read("refund-requested"));
            refund["id"] = (3050000001 + _payments.Sum(payment => payment.Refunds.Count)).ToString();
            refund["amount"] = JObject.Parse(body).Value<long>("amount");
            refund["currency"] = refunded.Currency;
            refunded.Refunds.Add(refund);

            return Answer(HttpStatusCode.Created, refund.ToString());
        }

        if (method == "GET" && path.Contains("/payments/", StringComparison.Ordinal))
        {
            var payment = _payments.FirstOrDefault(payment => path.EndsWith($"/payments/{payment.Id}", StringComparison.Ordinal));

            return payment is null
                ? Answer(HttpStatusCode.NotFound, ApiFixtures.Read("error-404"))
                : Answer(HttpStatusCode.OK, GetPaymentJson(payment));
        }

        if (method == "GET" && path.EndsWith("/events", StringComparison.Ordinal))
        {
            //newest first, as GoPay; one page
            return Answer(HttpStatusCode.OK, new JObject { ["items"] = new JArray(_events.AsEnumerable().Reverse().Select(item => item.DeepClone())) }.ToString());
        }

        throw new InvalidOperationException($"The fake GoPay has no answer for {method} {request.RequestUri}");
    }

    #endregion

    #region Nested classes

    /// <summary>
    /// A payment as GoPay has it
    /// </summary>
    public class Payment
    {
        public string Id { get; set; }

        public string OrderNumber { get; set; }

        public long Amount { get; set; }

        public string Currency { get; set; }

        public JObject Customer { get; set; }

        public string State { get; set; }

        public string GatewayUrl { get; set; }

        /// <summary>
        /// Gets the refunds of the payment, as GoPay lists them
        /// </summary>
        public List<JObject> Refunds { get; } = new();

        /// <summary>
        /// Gets or sets the recorded answer the state of the payment is answered with
        /// </summary>
        public string Fixture { get; set; }
    }

    #endregion
}
