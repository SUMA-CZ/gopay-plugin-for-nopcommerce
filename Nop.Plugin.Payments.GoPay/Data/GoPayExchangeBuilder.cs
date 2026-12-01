using FluentMigrator.Builders.Create.Table;
using Nop.Data.Extensions;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the exchange entity builder
/// </summary>
public class GoPayExchangeBuilder : NopEntityBuilder<GoPayExchange>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        table
            .WithColumn(nameof(GoPayExchange.CreatedOnUtc)).AsNopDateTime2().NotNullable().Indexed("IX_GoPayExchange_CreatedOnUtc")
            .WithColumn(nameof(GoPayExchange.GoId)).AsString(GoPayDefaults.ColumnLength.GoId).Nullable()
            .WithColumn(nameof(GoPayExchange.Method)).AsString(GoPayDefaults.ColumnLength.HttpMethod).Nullable()
            .WithColumn(nameof(GoPayExchange.GoPayPaymentId)).AsString(GoPayDefaults.ColumnLength.GoPayPaymentId).Nullable();
    }

    #endregion
}
