using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Http;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Customers;
using Nop.Services.Logging;

namespace Nop.Plugin.Payments.GoPay.Controllers;

/// <summary>
/// Represents the controller GoPay's server calls. It is not derived from the base controllers of the shop:
/// their filters would create a guest customer for every call
/// </summary>
public class GoPayNotificationController : Controller
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPaySynchronizer _synchronizer;
    private readonly GoPayWebhookService _webhookService;
    private readonly ICustomerService _customerService;
    private readonly IGoPayExchangeRecorder _exchangeRecorder;
    private readonly ILogger _logger;
    private readonly IWorkContext _workContext;

    #endregion

    #region Ctor

    public GoPayNotificationController(GoPayAccountStateService accountStateService,
        GoPayLocaleService localeService,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPaySynchronizer synchronizer,
        GoPayWebhookService webhookService,
        ICustomerService customerService,
        IGoPayExchangeRecorder exchangeRecorder,
        ILogger logger,
        IWorkContext workContext)
    {
        _accountStateService = accountStateService;
        _localeService = localeService;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _synchronizer = synchronizer;
        _webhookService = webhookService;
        _customerService = customerService;
        _exchangeRecorder = exchangeRecorder;
        _logger = logger;
        _workContext = workContext;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Make the built-in customer of background tasks the current customer. The call comes without a customer cookie:
    /// the first code that asked for the current customer would insert a new guest customer
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task SetBackgroundTaskCustomerAsync()
    {
        await _workContext.SetCurrentCustomerAsync(await _customerService.GetOrCreateBackgroundTaskUserAsync());

        //nopCommerce answers with the cookie of the current customer; a browser that opens this address must not become the built-in customer
        var cookieStart = $"{NopCookieDefaults.Prefix}{NopCookieDefaults.CustomerCookie}=";
        Response.Headers.SetCookie = Response.Headers.SetCookie
            .Where(cookie => cookie is null || !cookie.StartsWith(cookieStart, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    /// <summary>
    /// Record the notification among the exchanges with GoPay
    /// </summary>
    /// <param name="payment">Record of the payment the notification is about</param>
    /// <param name="createdOnUtc">Date and time the notification arrived</param>
    /// <param name="statusCode">HTTP status GoPay is answered with</param>
    /// <param name="durationMilliseconds">Time the notification took</param>
    /// <param name="error">What went wrong; null when nothing did</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task RecordAsync(GoPayPayment payment, DateTime createdOnUtc, int statusCode, int durationMilliseconds, string error)
    {
        var path = $"{Request.PathBase}{Request.Path}{Request.QueryString}";
        var record = new GoPayExchangeRecord
        {
            CreatedOnUtc = createdOnUtc,
            Direction = GoPayExchangeDirection.Notification,
            IsProduction = payment.IsProduction,
            GoId = payment.GoId,
            Method = Request.Method,
            Path = path,
            StatusCode = statusCode,
            DurationMilliseconds = durationMilliseconds,
            OrderId = payment.OrderId,
            GoPayPaymentId = payment.GoPayPaymentId,
            Error = error,
            RecordContent = (await _settingsProvider.GetSettingsAsync(payment.StoreId)).DebugLog
        };

        if (record.RecordContent)
        {
            //the call as it came; the recorder removes what must not be stored
            var content = new StringBuilder($"{Request.Method} {path} {Request.Protocol}\r\n");
            foreach (var header in Request.Headers)
                content.Append($"{header.Key}: {header.Value}\r\n");

            record.RequestContent = content.ToString();
        }

        await _exchangeRecorder.RecordAsync(record);
    }

    #endregion

    #region Methods

    /// <summary>
    /// GoPay tells that a payment changed its state. The call carries the payment identifier and nothing else and proves nothing;
    /// it leads to the status check. GoPay is answered 200 when the check is done or the shop does not know the payment,
    /// 503 when GoPay could not be asked or anything else failed, so that GoPay may call again
    /// </summary>
    /// <param name="id">GoPay payment identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    [HttpGet]
    public async Task<IActionResult> Notification(string id)
    {
        var createdOnUtc = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var statusCode = StatusCodes.Status200OK;
        GoPayPayment payment = null;
        string error = null;

        //anybody can call this address with anything: what is not a payment of the shop changes nothing and is not recorded (NOT-6)
        //(nothing longer than the column of the payment identifier can be a payment of the shop)
        id = id?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > GoPayDefaults.ColumnLength.GoPayPaymentId)
            return Ok();

        try
        {
            await SetBackgroundTaskCustomerAsync();

            payment = await _paymentRecordService.GetByGoPayPaymentIdAsync(id);
            if (payment is null)
                return Ok();

            await _accountStateService.UpdateAsync(payment.IsProduction, payment.GoId, state => state.LastNotificationOnUtc = createdOnUtc);

            //a refusal to act (a payment that does not match its order) will not change by another call, so only a check that was not made asks for one
            var result = await _synchronizer.SynchronizeAsync(payment.GoPayPaymentId, GoPayDefaults.SignalSource.NOTIFICATION);
            //and a check that can never be made (GoPay does not know the payment, its credentials are gone) is not worth repeating
            if (result is null || (result.Outcome == GoPaySyncOutcome.NotChecked && !result.IsPermanentFailure))
            {
                statusCode = StatusCodes.Status503ServiceUnavailable;
                error = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.Notification.NotChecked", payment.StoreId);
            }
        }
        catch (Exception exception)
        {
            statusCode = StatusCodes.Status503ServiceUnavailable;
            error = exception.Message;

            try
            {
                var message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.Notification.Failed", payment?.StoreId ?? 0, id);
                await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix}: {message}", exception);
            }
            catch
            {
                //the log is not available either; GoPay is still told to call again
            }
        }

        try
        {
            if (payment is not null)
                await RecordAsync(payment, createdOnUtc, statusCode, (int)stopwatch.ElapsedMilliseconds, error);
        }
        catch
        {
            //a failure to record must not change the answer
        }

        return StatusCode(statusCode);
    }

    /// <summary>
    /// Receive a webhook of GoPay: a signed event. See <see cref="GoPayWebhookService.ReceiveAsync"/>
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains 200 once the event is stored, 401 for a signature that was not accepted,
    /// 400 for a body that is not an event, 500 when the event could not be stored
    /// </returns>
    [HttpPost]
    public async Task<IActionResult> Webhook()
    {
        var createdOnUtc = DateTime.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var statusCode = StatusCodes.Status500InternalServerError;
        GoPayCredentials account = null;
        string reason = null;
        byte[] body = [];
        try
        {
            await SetBackgroundTaskCustomerAsync();

            //the exact bytes: the signature is made over them
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            int read;
            while ((read = await Request.Body.ReadAsync(chunk)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > GoPayDefaults.WebhookBodyLimit)
                    return BadRequest();
            }

            body = buffer.ToArray();
            (statusCode, account, reason) = await _webhookService.ReceiveAsync(body, Request.Headers[GoPayDefaults.WebhookSignatureHeader].ToString());
        }
        catch (Exception exception)
        {
            reason = exception.Message;
            try
            {
                await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix}: A webhook could not be received. {exception.Message}", exception);
            }
            catch
            {
                //GoPay is still told to send it again
            }
        }

        try
        {
            //a webhook nobody could check is not recorded: anybody can send one
            if (account is not null)
            {
                var record = new GoPayExchangeRecord
                {
                    CreatedOnUtc = createdOnUtc,
                    Direction = GoPayExchangeDirection.Webhook,
                    IsProduction = account.IsProduction,
                    GoId = account.GoId,
                    Method = Request.Method,
                    Path = $"{Request.PathBase}{Request.Path}",
                    StatusCode = statusCode,
                    DurationMilliseconds = (int)stopwatch.ElapsedMilliseconds,
                    Error = reason,
                    RecordContent = account.RecordContent
                };
                if (record.RecordContent)
                    record.RequestContent = $"{Request.Method} {record.Path}\r\n\r\n{Encoding.UTF8.GetString(body)}";

                await _exchangeRecorder.RecordAsync(record);
            }
        }
        catch
        {
            //a failure to record must not change the answer
        }

        return StatusCode(statusCode);
    }

    #endregion
}
