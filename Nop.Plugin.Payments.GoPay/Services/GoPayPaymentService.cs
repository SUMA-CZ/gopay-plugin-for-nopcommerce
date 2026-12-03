using System.Globalization;
using Nop.Core;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Services.Common;
using Nop.Services.Directory;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Stores;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that creates GoPay payments for orders
/// </summary>
public class GoPayPaymentService
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayAlertService _alertService;
    private readonly GoPayCurrencyService _currencyService;
    private readonly GoPayHttpClient _goPayHttpClient;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayPayAgainService _payAgainService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPaySynchronizer _synchronizer;
    private readonly IAddressService _addressService;
    private readonly ICountryService _countryService;
    private readonly ILogger _logger;
    private readonly INopUrlHelper _nopUrlHelper;
    private readonly IOrderService _orderService;
    private readonly IRepository<Order> _orderRepository;
    private readonly IStoreService _storeService;

    /// <summary>
    /// The name of the text sent to GoPay as the description of the payment
    /// </summary>
    private const string DESCRIPTION_RESOURCE = "Plugins.Payments.GoPay.Payment.Description";

    /// <summary>
    /// The longest values GoPay takes (documentation release 5.2.0: Payment Create Request, Customer);
    /// for the order number see <see cref="GoPayDefaults.OrderNumberLength"/>
    /// </summary>
    private const int ORDER_DESCRIPTION_LENGTH = 256;
    private const int CUSTOMER_NAME_LENGTH = 256;
    private const int CUSTOMER_VALUE_LENGTH = 128;

    /// <summary>
    /// The highest number of digits of a phone number in the international format (E.164)
    /// </summary>
    private const int PHONE_NUMBER_DIGITS = 15;

    #endregion

    #region Ctor

    public GoPayPaymentService(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayCurrencyService currencyService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayPayAgainService payAgainService,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPaySynchronizer synchronizer,
        IAddressService addressService,
        ICountryService countryService,
        ILogger logger,
        INopUrlHelper nopUrlHelper,
        IOrderService orderService,
        IRepository<Order> orderRepository,
        IStoreService storeService)
    {
        _accountStateService = accountStateService;
        _alertService = alertService;
        _currencyService = currencyService;
        _goPayHttpClient = goPayHttpClient;
        _localeService = localeService;
        _payAgainService = payAgainService;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _synchronizer = synchronizer;
        _addressService = addressService;
        _countryService = countryService;
        _logger = logger;
        _nopUrlHelper = nopUrlHelper;
        _orderService = orderService;
        _orderRepository = orderRepository;
        _storeService = storeService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Trim a value and cut it to the length GoPay takes
    /// </summary>
    /// <param name="value">Value</param>
    /// <param name="maxLength">The longest value GoPay takes</param>
    /// <returns>Value; null when there is none, so that it is left out of the request</returns>
    private static string Clean(string value, int maxLength)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;

        return value.Length > maxLength ? value[..maxLength].TrimEnd() : value;
    }

    /// <summary>
    /// Get a phone number in the international format. A number is sent to GoPay only when, with spaces and punctuation removed,
    /// it starts with "+" or "00" ("00" becomes "+") and has nothing but digits after that. No prefix is guessed from the country
    /// </summary>
    /// <param name="phoneNumber">Phone number as the customer wrote it</param>
    /// <returns>Phone number as "+" and digits; null when the number is not in the international format</returns>
    private static string GetInternationalPhoneNumber(string phoneNumber)
    {
        if (string.IsNullOrWhiteSpace(phoneNumber))
            return null;

        //"+" is kept, every other sign and every space goes
        var number = new string(phoneNumber
            .Where(character => character == '+' || !(char.IsWhiteSpace(character) || char.IsPunctuation(character) || char.IsSymbol(character) || char.IsControl(character)))
            .ToArray());

        if (number.StartsWith("00", StringComparison.Ordinal))
            number = $"+{number[2..]}";

        if (!number.StartsWith('+'))
            return null;

        var digits = number[1..];
        if (digits.Length == 0 || digits.Length > PHONE_NUMBER_DIGITS || digits[0] == '0' || !digits.All(char.IsAsciiDigit))
            return null;

        return number;
    }

    /// <summary>
    /// Write an error to the system log; a failure to write it is ignored
    /// </summary>
    /// <param name="message">Message</param>
    /// <param name="exception">Exception</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task LogErrorAsync(string message, Exception exception = null)
    {
        try
        {
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} {message}", exception);
        }
        catch
        {
            //ignored
        }
    }

    /// <summary>
    /// Get the description of the payment in the language the customer ordered in
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="orderNumber">Order number</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the description
    /// </returns>
    private async Task<string> GetDescriptionAsync(Order order, string orderNumber)
    {
        return await _localeService.GetTextAsync(DESCRIPTION_RESOURCE, order.CustomerLanguageId, orderNumber);
    }

    /// <summary>
    /// Get the customer details GoPay receives: the e-mail, the name, the phone and the address of the billing address, nothing else
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the customer details
    /// </returns>
    private async Task<PaymentCustomer> GetCustomerAsync(Order order)
    {
        var address = await _addressService.GetAddressByIdAsync(order.BillingAddressId);
        if (address is null)
            return new PaymentCustomer();

        return new PaymentCustomer
        {
            Email = Clean(address.Email, CUSTOMER_VALUE_LENGTH),
            FirstName = Clean(address.FirstName, CUSTOMER_NAME_LENGTH),
            LastName = Clean(address.LastName, CUSTOMER_NAME_LENGTH),
            PhoneNumber = GetInternationalPhoneNumber(address.PhoneNumber),
            Street = Clean(address.Address1, CUSTOMER_VALUE_LENGTH),
            City = Clean(address.City, CUSTOMER_VALUE_LENGTH),
            PostalCode = Clean(address.ZipPostalCode, CUSTOMER_VALUE_LENGTH),
            CountryCode = Clean((await _countryService.GetCountryByAddressAsync(address))?.ThreeLetterIsoCode, CUSTOMER_VALUE_LENGTH)?.ToUpperInvariant()
        };
    }

    /// <summary>
    /// Prepare the request for a new payment of an order
    /// </summary>
    /// <param name="order">Order as stored in the shop</param>
    /// <param name="charge">What is charged</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the request
    /// </returns>
    private async Task<PaymentCreateRequest> PrepareRequestAsync(Order order, GoPayCharge charge)
    {
        //GoPay sends the customer and the notification to the store the order was placed in, whatever host the current request came to.
        //nopCommerce cannot build a route address for another store, so it is the address of the store and a fixed path
        var storeUrl = (await _storeService.GetStoreByIdAsync(order.StoreId))?.Url?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(storeUrl))
            throw new NopException($"The store {order.StoreId} of the order has no URL");

        var orderNumber = Clean(order.CustomOrderNumber, GoPayDefaults.OrderNumberLength) ?? order.Id.ToString(CultureInfo.InvariantCulture);

        return new PaymentCreateRequest
        {
            Amount = charge.AmountInMinorUnits,
            Currency = charge.CurrencyCode,
            OrderNumber = orderNumber,
            OrderDescription = Clean(await GetDescriptionAsync(order, orderNumber), ORDER_DESCRIPTION_LENGTH),
            Customer = await GetCustomerAsync(order),
            Callback = new PaymentCallback
            {
                ReturnUrl = $"{storeUrl}/{GoPayDefaults.ReturnPath}",
                NotificationUrl = $"{storeUrl}/{GoPayDefaults.NotificationPath}"
            }
        };
    }

    /// <summary>
    /// Get the payment of an order the customer can continue with
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment record; null when a new payment is to be created
    /// </returns>
    private async Task<GoPayPayment> FindReusablePaymentAsync(Order order)
    {
        try
        {
            var payment = await _payAgainService.FindReusablePaymentAsync(order);

            return string.IsNullOrWhiteSpace(payment?.GatewayUrl) ? null : payment;
        }
        catch (Exception exception)
        {
            //a new payment serves the customer as well
            await LogErrorAsync($"The payments of the order {order.CustomOrderNumber} (ID {order.Id}) could not be searched for one to continue with; a new one is created. {exception.Message}", exception);

            return null;
        }
    }

    /// <summary>
    /// Get a value indicating whether an earlier payment of an order stands in the way of a new one: its result is not known yet
    /// or it was paid. What the shop has stored can be out of date (nopCommerce's "Retry payment" button leads here without a check),
    /// so GoPay is asked about the payments that can still become paid, unless it was asked a moment ago
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when a new payment could charge the customer twice
    /// </returns>
    private async Task<bool> HasPaymentInTheWayAsync(Order order)
    {
        try
        {
            var checkedAfterUtc = DateTime.UtcNow - GoPayDefaults.PaymentCheckFreshness;
            foreach (var payment in await _paymentRecordService.GetByOrderIdAsync(order.Id))
            {
                if (!GoPayDefaults.PaymentState.Closed.Contains(payment.State, StringComparer.OrdinalIgnoreCase) && !(payment.LastCheckedOnUtc > checkedAfterUtc))
                    await _synchronizer.SynchronizeAsync(payment.GoPayPaymentId, GoPayDefaults.SignalSource.PAY_AGAIN);
            }

            return await _payAgainService.HasPaymentUnderWayAsync(order) || await _payAgainService.HasPaidPaymentAsync(order);
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"The earlier payments of the order {order.CustomOrderNumber} (ID {order.Id}) could not be looked at; a new one is created. {exception.Message}", exception);

            return false;
        }
    }

    /// <summary>
    /// Write a note to an order, hidden from the customer; a failure to write it is logged and otherwise ignored
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="note">Note</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task WriteNoteAsync(Order order, string note)
    {
        try
        {
            await _orderService.InsertOrderNoteAsync(new OrderNote
            {
                OrderId = order.Id,
                Note = note,
                DisplayToCustomer = false,
                CreatedOnUtc = DateTime.UtcNow
            });
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"A note could not be written to the order {order.CustomOrderNumber} (ID {order.Id}). {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Write the note about a created payment to its order. A payment in the fallback currency gets the currency, the amount and the rate too
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="payment">Payment record</param>
    /// <param name="charge">What is charged</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task WriteCreatedNoteAsync(Order order, GoPayPayment payment, GoPayCharge charge)
    {
        try
        {
            var note = charge.IsFallbackCurrency
                ? await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Payment.Note.CreatedInFallbackCurrency", order.StoreId,
                    payment.GoPayPaymentId, charge.CurrencyCode, FormatAmount(charge.Amount), charge.Rate.ToString("0.########", CultureInfo.InvariantCulture))
                : await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Payment.Note.Created", order.StoreId, payment.GoPayPaymentId);

            await WriteNoteAsync(order, note);
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"The note about the GoPay payment {payment.GoPayPaymentId} could not be written to the order {order.CustomOrderNumber} (ID {order.Id}). {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Write an amount the way it is put into notes and alerts
    /// </summary>
    /// <param name="amount">Amount</param>
    /// <returns>Amount with two decimals</returns>
    private static string FormatAmount(decimal amount)
    {
        return amount.ToString("0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Get the result that sends the customer to the "payment failed" page
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>Result; without an address when it cannot be built, the caller then builds its own</returns>
    private GoPayStartResult GetFailedResult(Order order)
    {
        var result = new GoPayStartResult();
        try
        {
            if (order is not null)
                result.RedirectUrl = _nopUrlHelper.RouteUrl(GoPayDefaults.Route.PaymentFailed, new { orderId = order.Id });
        }
        catch
        {
            //ignored
        }

        return result;
    }

    /// <summary>
    /// Record that the payment of an order could not be created: one note on the order with the plain sentence followed by
    /// GoPay's own values, and the alert service is told (it alerts the merchant once per cause, and about payments that
    /// cannot be created only when that repeats). The order is not changed otherwise. This method never throws
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="alertCode">Alert code; null when the merchant was alerted about the cause before: the system log then gets an ordinary entry</param>
    /// <param name="resourceName">Name of the text with the plain sentence</param>
    /// <param name="goPayDetails">GoPay's own values</param>
    /// <param name="goPayPaymentId">GoPay payment identifier, when GoPay created the payment</param>
    /// <param name="arguments">Values for the placeholders of the sentence</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result that sends the customer to the "payment failed" page
    /// </returns>
    private async Task<GoPayStartResult> FailAsync(Order order, string alertCode, string resourceName,
        string goPayDetails = null, string goPayPaymentId = null, params object[] arguments)
    {
        string sentence = null;
        try
        {
            sentence = await _localeService.GetMerchantTextAsync(resourceName, order?.StoreId ?? 0, arguments);
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"The text '{resourceName}' could not be read. {exception.Message}", exception);
        }

        if (order is not null)
        {
            var note = string.IsNullOrWhiteSpace(goPayDetails) ? sentence : $"{sentence} GoPay: {goPayDetails}";
            await WriteNoteAsync(order, GoPayRedactor.RemoveSecrets(note?.Trim()) ?? resourceName);
        }

        if (alertCode is null)
        {
            await LogErrorAsync(GoPayRedactor.RemoveSecrets($"{sentence} Order: {order?.CustomOrderNumber} (ID {order?.Id}). GoPay: {goPayDetails}"));

            return GetFailedResult(order);
        }

        try
        {
            await _alertService.RaiseAsync(alertCode, new GoPayAlertContext
            {
                //a refused currency is one cause per currency, whatever number of customers meet it
                Key = alertCode == GoPayDefaults.AlertCode.CURRENCY_REFUSED ? arguments?.FirstOrDefault()?.ToString() : null,
                Message = sentence,
                Order = order,
                GoPayPaymentId = goPayPaymentId,
                GoPayDetails = goPayDetails
            });
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"The alert '{alertCode}' could not be raised. {exception.Message}", exception);
        }

        return GetFailedResult(order);
    }

    /// <summary>
    /// Record that GoPay did not create the payment of an order
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="exception">What the call to GoPay ended with</param>
    /// <param name="credentials">Credentials the call was made with</param>
    /// <param name="charge">What was to be charged</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result that sends the customer to the "payment failed" page
    /// </returns>
    private async Task<GoPayStartResult> FailByGoPayAsync(Order order, GoPayApiException exception, GoPayCredentials credentials, GoPayCharge charge)
    {
        if (exception.CredentialsRejected)
        {
            //the payment option leaves the checkout until the credentials are accepted again
            var news = true;
            try
            {
                news = await _accountStateService.SetCredentialsRejectedAsync(credentials.IsProduction, credentials.GoId, exception.GoPayDetails);
            }
            catch (Exception stateException)
            {
                await LogErrorAsync($"The rejected credentials of the account {credentials.AccountKey} could not be recorded. {stateException.Message}", stateException);
            }

            //the merchant is alerted when the credentials stop being accepted, not with every order paid again after that
            return await FailAsync(order, news ? GoPayDefaults.AlertCode.CREDENTIALS_REJECTED : null, "Plugins.Payments.GoPay.Payment.Failed.CredentialsRejected",
                exception.GoPayDetails);
        }

        if (exception.NoAnswer)
        {
            return await FailAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, "Plugins.Payments.GoPay.Payment.Failed.NoAnswer",
                exception.GoPayDetails);
        }

        //an answer that reports success and cannot be read has no words of GoPay; what is wrong with it is in the message
        var goPayDetails = exception.StatusCode is >= 200 and < 300 ? exception.Message : exception.GoPayDetails;

        if (IsCurrencyRefused(exception))
        {
            return await FailAsync(order, GoPayDefaults.AlertCode.CURRENCY_REFUSED, "Plugins.Payments.GoPay.Payment.Failed.CurrencyRefused",
                goPayDetails, null, charge.CurrencyCode);
        }

        return await FailAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, "Plugins.Payments.GoPay.Payment.Failed.Refused",
            goPayDetails, null, FormatAmount(charge.Amount), charge.CurrencyCode);
    }

    /// <summary>
    /// Get a value indicating whether GoPay refused a payment because of its currency.
    /// GoPay does not document its answer to a currency the contract of the eshop does not cover; a refused request
    /// whose error names the currency is taken as such
    /// </summary>
    /// <param name="exception">What the call to GoPay ended with</param>
    /// <returns>True when the refusal is about the currency</returns>
    private static bool IsCurrencyRefused(GoPayApiException exception)
    {
        return exception.StatusCode is >= 400 and < 500 &&
            new[] { exception.Error, exception.GoPayMessage, exception.Detail }
                .Any(value => value?.Contains("currency", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Start the payment of an order and say where to send the customer.
    /// The customer continues with the payment returned by <see cref="GoPayPayAgainService.FindReusablePaymentAsync"/> when there is one.
    /// No payment is created while an earlier one is under way or was paid and has not reached the order yet.
    /// Otherwise a payment is created at GoPay for the amount and currency given by <see cref="GoPayCurrencyService.GetOrderChargeAsync"/>,
    /// with the settings of the order's store; its record is stored and a note is written to the order.
    /// When the payment cannot be created the order stays unpaid, a note is written, the merchant is alerted
    /// and the result leads to the "payment failed" page. This method never throws
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result with the address to send the customer to
    /// </returns>
    public virtual async Task<GoPayStartResult> StartAsync(Order order)
    {
        string goPayPaymentId = null;
        try
        {
            ArgumentNullException.ThrowIfNull(order);

            //every path has to charge the same figure, so the order is read from the database again, past the cache of the request:
            //the order a multi-step checkout hands over still carries a currency rate that is not rounded as the stored one is
            var orderId = order.Id;
            order = await _orderRepository.Table.FirstOrDefaultAsync(storedOrder => storedOrder.Id == orderId)
                ?? throw new NopException($"The order {order.CustomOrderNumber} (ID {orderId}) is not in the database");

            //only an unpaid, living order of this payment method gets a payment
            if (order.Deleted || order.OrderStatus == OrderStatus.Cancelled || order.PaymentStatus != PaymentStatus.Pending ||
                !GoPayDefaults.SystemName.Equals(order.PaymentMethodSystemName, StringComparison.OrdinalIgnoreCase))
            {
                await LogErrorAsync($"No payment was created for the order {order.CustomOrderNumber} (ID {order.Id}): it is not an unpaid order of this payment method " +
                    $"(order status {order.OrderStatus}, payment status {order.PaymentStatus}, payment method {order.PaymentMethodSystemName}).");

                return GetFailedResult(order);
            }

            var reusablePayment = await FindReusablePaymentAsync(order);
            if (reusablePayment is not null)
                return new GoPayStartResult { Success = true, RedirectUrl = reusablePayment.GatewayUrl, Payment = reusablePayment, Continued = true };

            //a second payment next to one that is under way or was paid could charge the customer twice (PAY-6);
            //the "payment failed" page tells the customer how the order stands
            if (await HasPaymentInTheWayAsync(order))
                return GetFailedResult(order);

            //credentials and environment of the store the order was placed in
            var settings = await _settingsProvider.GetSettingsAsync(order.StoreId);
            var credentials = _settingsProvider.GetActiveCredentials(settings);
            if (credentials is null)
                return await FailAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, "Plugins.Payments.GoPay.Payment.Failed.NotConfigured");

            var charge = await _currencyService.GetOrderChargeAsync(order, settings);
            if (charge is null)
            {
                return await FailAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, "Plugins.Payments.GoPay.Payment.Failed.NoCurrency",
                    null, null, order.CustomerCurrencyCode);
            }

            var request = await PrepareRequestAsync(order, charge);

            PaymentDetails details;
            try
            {
                details = await _goPayHttpClient.CreatePaymentAsync(credentials, request, order.Id);
            }
            catch (GoPayApiException exception)
            {
                return await FailByGoPayAsync(order, exception, credentials, charge);
            }

            //from here on GoPay has a payment: whatever fails, the merchant is told its identifier
            goPayPaymentId = details.Id;
            if (string.IsNullOrWhiteSpace(details.GatewayUrl))
                throw new NopException($"GoPay's answer about the payment {details.Id} has no gateway address");

            var payment = new GoPayPayment
            {
                OrderId = order.Id,
                StoreId = order.StoreId,
                GoPayPaymentId = details.Id,
                IsProduction = credentials.IsProduction,
                GoId = credentials.GoId,
                AmountInMinorUnits = charge.AmountInMinorUnits,
                CurrencyCode = charge.CurrencyCode,
                Rate = charge.Rate,
                OrderNumber = request.OrderNumber,
                State = string.IsNullOrWhiteSpace(details.State) ? GoPayDefaults.PaymentState.CREATED : details.State,
                GatewayUrl = details.GatewayUrl,
                LastResponse = details.Json,
                CreatedOnUtc = DateTime.UtcNow
            };
            await _paymentRecordService.InsertAsync(payment);

            await WriteCreatedNoteAsync(order, payment, charge);

            return new GoPayStartResult { Success = true, RedirectUrl = payment.GatewayUrl, Payment = payment };
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"The payment of the order {order?.CustomOrderNumber} (ID {order?.Id}) could not be started" +
                $"{(goPayPaymentId is null ? null : $"; GoPay payment {goPayPaymentId}")}. {exception.Message}", exception);

            //a payment GoPay created and the shop could not keep is never offered to the customer: nothing would mark the order as paid
            return goPayPaymentId is null
                ? await FailAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, "Plugins.Payments.GoPay.Payment.Failed.Error")
                : await FailAsync(order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, "Plugins.Payments.GoPay.Payment.Failed.NotStored",
                    null, goPayPaymentId, goPayPaymentId);
        }
    }

    #endregion
}
