using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the migration that adds the alert table to a shop that has an older version of the plugin installed.
/// A new installation gets the table from <see cref="SchemaMigration"/>
/// </summary>
[NopMigration("2026-12-01 22:26:41", "Payments.GoPay 0.3.0. Alerts", MigrationProcessType.Update)]
public class AlertMigration : Migration
{
    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        this.CreateTableIfNotExists<GoPayAlert>();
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
