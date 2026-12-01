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
            .WithColumn(nameof(GoPayPayment.GoPayPaymentId)).AsString(100).NotNullable().Unique("AK_GoPayPayment_GoPayPaymentId")
            .WithColumn(nameof(GoPayPayment.GoId)).AsString(50).NotNullable()
            .WithColumn(nameof(GoPayPayment.CurrencyCode)).AsString(10).NotNullable()
            .WithColumn(nameof(GoPayPayment.Rate)).AsDecimal(18, 8).NotNullable()
            .WithColumn(nameof(GoPayPayment.OrderNumber)).AsString(128).NotNullable()
            .WithColumn(nameof(GoPayPayment.State)).AsString(50).NotNullable()
            .WithColumn(nameof(GoPayPayment.PaymentInstrument)).AsString(100).Nullable();
    }

    #endregion
}
