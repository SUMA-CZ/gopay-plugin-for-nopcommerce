using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Newtonsoft.Json;
using Nop.Services.Messages;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that tells the merchant, on the admin order page, that GoPay accepted a refund request.
/// The notice waits in TempData until the page of the order is opened: the "Partial refund" window renders the
/// notifications of nopCommerce itself and closes at once, so a notification added there would never be seen
/// </summary>
public class GoPayRefundNoticeService
{
    #region Fields

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly INotificationService _notificationService;
    private readonly ITempDataDictionaryFactory _tempDataDictionaryFactory;

    #endregion

    #region Ctor

    public GoPayRefundNoticeService(IHttpContextAccessor httpContextAccessor,
        INotificationService notificationService,
        ITempDataDictionaryFactory tempDataDictionaryFactory)
    {
        _httpContextAccessor = httpContextAccessor;
        _notificationService = notificationService;
        _tempDataDictionaryFactory = tempDataDictionaryFactory;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get the TempData of the current request
    /// </summary>
    /// <returns>TempData; null outside a request (a schedule task)</returns>
    private ITempDataDictionary GetTempData()
    {
        var httpContext = _httpContextAccessor.HttpContext;

        return httpContext is null ? null : _tempDataDictionaryFactory.GetTempData(httpContext);
    }

    /// <summary>
    /// Get the key of the notices of an order in TempData
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>Key</returns>
    private static string GetKey(int orderId)
    {
        return $"{GoPayDefaults.SystemName}.RefundNotices.{orderId}";
    }

    #endregion

    #region Methods

    /// <summary>
    /// Keep a notice for the next time the admin page of the order is opened. Outside a request nothing is kept
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <param name="notice">Notice</param>
    public virtual void Add(int orderId, string notice)
    {
        var tempData = GetTempData();
        if (tempData is null || string.IsNullOrEmpty(notice))
            return;

        var notices = Peek(orderId).ToList();
        notices.Add(notice);
        tempData[GetKey(orderId)] = JsonConvert.SerializeObject(notices);
    }

    /// <summary>
    /// Get the notices that wait for the admin page of an order, without removing them
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>Notices, oldest first</returns>
    public virtual IList<string> Peek(int orderId)
    {
        return GetTempData()?.Peek(GetKey(orderId)) is string value
            ? JsonConvert.DeserializeObject<List<string>>(value) ?? new List<string>()
            : new List<string>();
    }

    /// <summary>
    /// Get the notices that wait for the admin page of an order, and remove them
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>Notices, oldest first</returns>
    public virtual IList<string> Take(int orderId)
    {
        var notices = Peek(orderId);
        if (notices.Any())
            GetTempData().Remove(GetKey(orderId));

        return notices;
    }

    /// <summary>
    /// Show the notices that wait for the admin page of an order as success notifications of nopCommerce, and remove them.
    /// Called while the page of the order is prepared, before nopCommerce renders its notifications
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    public virtual void Show(int orderId)
    {
        foreach (var notice in Take(orderId))
            _notificationService.SuccessNotification(notice);
    }

    #endregion
}
