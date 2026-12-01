using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the migration that adds the refund table to a shop that has an older version of the plugin installed.
/// A new installation gets the table from <see cref="SchemaMigration"/>
/// </summary>
[NopMigration("2026-12-01 20:11:47", "Payments.GoPay 0.2.0. Refunds", MigrationProcessType.Update)]
public class RefundMigration : Migration
{
    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        this.CreateTableIfNotExists<GoPayRefund>();
    }

    /// <summary>
    /// Collects the DOWN migration expressions
    /// </summary>
    public override void Down()
    {
        //nothing: the plugin tables are kept, see SchemaMigration
    }

    #endregion
}
