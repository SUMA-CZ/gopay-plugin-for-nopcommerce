using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the GoPay event entity builder
/// </summary>
public class GoPayEventBuilder : NopEntityBuilder<GoPayEvent>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        table
            .WithColumn(nameof(GoPayEvent.EventId)).AsString(GoPayDefaults.ColumnLength.EventId).NotNullable().Unique("AK_GoPayEvent_EventId")
            .WithColumn(nameof(GoPayEvent.Type)).AsString(GoPayDefaults.ColumnLength.EventType).NotNullable()
            .WithColumn(nameof(GoPayEvent.GoPayPaymentId)).AsString(GoPayDefaults.ColumnLength.GoPayPaymentId).Nullable()
            .WithColumn(nameof(GoPayEvent.GoPayRefundId)).AsString(GoPayDefaults.ColumnLength.GoPayRefundId).Nullable()
            .WithColumn(nameof(GoPayEvent.GoId)).AsString(GoPayDefaults.ColumnLength.GoId).NotNullable();
    }

    #endregion
}
