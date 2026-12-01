using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the alert entity builder
/// </summary>
public class GoPayAlertBuilder : NopEntityBuilder<GoPayAlert>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        table
            .WithColumn(nameof(GoPayAlert.AlertKey)).AsString(GoPayDefaults.ColumnLength.AlertKey).NotNullable().Unique("AK_GoPayAlert_AlertKey")
            .WithColumn(nameof(GoPayAlert.AlertCode)).AsString(GoPayDefaults.ColumnLength.AlertCode).NotNullable()
            .WithColumn(nameof(GoPayAlert.GoPayPaymentId)).AsString(GoPayDefaults.ColumnLength.GoPayPaymentId).Nullable();
    }

    #endregion
}
