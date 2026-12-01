using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the GoPay payment entity builder
/// </summary>
public class GoPayPaymentBuilder : NopEntityBuilder<GoPayPayment>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        //no foreign key to the order: orders are only marked as deleted and the payment records stay
        table
            .WithColumn(nameof(GoPayPayment.OrderId)).AsInt32().NotNullable().Indexed("IX_GoPayPayment_OrderId")
            .WithColumn(nameof(GoPayPayment.GoPayPaymentId)).AsString(GoPayDefaults.ColumnLength.GoPayPaymentId).NotNullable().Unique("AK_GoPayPayment_GoPayPaymentId")
            .WithColumn(nameof(GoPayPayment.GoId)).AsString(GoPayDefaults.ColumnLength.GoId).NotNullable()
            .WithColumn(nameof(GoPayPayment.CurrencyCode)).AsString(GoPayDefaults.ColumnLength.CurrencyCode).NotNullable()
            .WithColumn(nameof(GoPayPayment.Rate)).AsDecimal(18, GoPayDefaults.RateDecimals).NotNullable()
            .WithColumn(nameof(GoPayPayment.OrderNumber)).AsString(GoPayDefaults.ColumnLength.OrderNumber).NotNullable()
            .WithColumn(nameof(GoPayPayment.State)).AsString(GoPayDefaults.ColumnLength.State).NotNullable()
            .WithColumn(nameof(GoPayPayment.PaymentInstrument)).AsString(GoPayDefaults.ColumnLength.PaymentInstrument).Nullable();
    }

    #endregion
}
