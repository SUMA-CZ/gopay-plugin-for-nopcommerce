using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the account state entity builder
/// </summary>
public class GoPayAccountStateBuilder : NopEntityBuilder<GoPayAccountState>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        table
            .WithColumn(nameof(GoPayAccountState.AccountKey)).AsString(GoPayDefaults.ColumnLength.AccountKey).NotNullable().Unique("AK_GoPayAccountState_AccountKey")
            .WithColumn(nameof(GoPayAccountState.GoId)).AsString(GoPayDefaults.ColumnLength.GoId).NotNullable();
    }

    #endregion
}
