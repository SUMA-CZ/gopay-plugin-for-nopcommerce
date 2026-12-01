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
            .WithColumn(nameof(GoPayEvent.EventId)).AsString(100).NotNullable().Unique("AK_GoPayEvent_EventId")
            .WithColumn(nameof(GoPayEvent.Type)).AsString(100).NotNullable()
            .WithColumn(nameof(GoPayEvent.GoPayPaymentId)).AsString(100).Nullable()
            .WithColumn(nameof(GoPayEvent.GoPayRefundId)).AsString(100).Nullable()
            .WithColumn(nameof(GoPayEvent.GoId)).AsString(50).NotNullable();
    }

    #endregion
}
