using FluentMigrator.Builders.Create.Table;
using Nop.Data.Mapping.Builders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the claim entity builder
/// </summary>
public class GoPayClaimBuilder : NopEntityBuilder<GoPayClaim>
{
    #region Methods

    /// <summary>
    /// Apply entity configuration
    /// </summary>
    /// <param name="table">Create table expression builder</param>
    public override void MapEntity(CreateTableExpressionBuilder table)
    {
        //the unique index is what makes an effect happen once: only one insert of a key gets through
        table
            .WithColumn(nameof(GoPayClaim.ClaimKey)).AsString(GoPayDefaults.ColumnLength.ClaimKey).NotNullable().Unique("AK_GoPayClaim_ClaimKey");
    }

    #endregion
}
