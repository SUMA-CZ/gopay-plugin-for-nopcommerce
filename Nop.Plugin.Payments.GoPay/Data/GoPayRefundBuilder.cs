using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the GoPay refund entity builder
/// </summary>
public class GoPayRefundBuilder : NopEntityBuilder<GoPayRefund>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        //no foreign keys: the payment records and the orders stay whatever happens to each other
        table
            .WithColumn(nameof(GoPayRefund.GoPayRefundId)).AsString(GoPayDefaults.ColumnLength.GoPayRefundId).NotNullable().Unique("AK_GoPayRefund_GoPayRefundId")
            .WithColumn(nameof(GoPayRefund.PaymentRecordId)).AsInt32().NotNullable().Indexed("IX_GoPayRefund_PaymentRecordId")
            .WithColumn(nameof(GoPayRefund.GoPayPaymentId)).AsString(GoPayDefaults.ColumnLength.GoPayPaymentId).NotNullable()
            .WithColumn(nameof(GoPayRefund.OrderId)).AsInt32().NotNullable().Indexed("IX_GoPayRefund_OrderId")
            .WithColumn(nameof(GoPayRefund.CurrencyCode)).AsString(GoPayDefaults.ColumnLength.CurrencyCode).NotNullable()
            .WithColumn(nameof(GoPayRefund.OrderAmount)).AsDecimal(18, 4).Nullable()
            .WithColumn(nameof(GoPayRefund.OrderRefundedAmountBefore)).AsDecimal(18, 4).Nullable()
            .WithColumn(nameof(GoPayRefund.State)).AsString(GoPayDefaults.ColumnLength.State).NotNullable();
    }

    #endregion
}
