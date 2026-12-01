using FluentMigrator;
using Nop.Data.Extensions;
using Nop.Data.Migrations;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Data;

/// <summary>
/// Represents the migration that creates the plugin tables.
/// A change of the tables made in a later version goes into an Update migration and also here,
/// because on a reinstall nopCommerce does not run Update migrations and the kept tables may come from an older version
/// </summary>
[NopMigration("2026-12-01 14:07:13", "Payments.GoPay base schema", MigrationProcessType.Installation)]
public class SchemaMigration : Migration
{
    #region Methods

    /// <summary>
    /// Collect the UP migration expressions
    /// </summary>
    public override void Up()
    {
        this.CreateTableIfNotExists<GoPayPayment>();
        this.CreateTableIfNotExists<GoPayClaim>();
        this.CreateTableIfNotExists<GoPayEvent>();
        this.CreateTableIfNotExists<GoPayAccountState>();
        this.CreateTableIfNotExists<GoPayExchange>();
        this.CreateTableIfNotExists<GoPayRefund>();
        this.CreateTableIfNotExists<GoPayAlert>();
    }

    /// <summary>
    /// Collects the DOWN migration expressions
    /// </summary>
    public override void Down()
    {
        //nothing: the plugin tables are kept when the plugin is uninstalled, so that a reinstall still knows the payments
    }

    #endregion
}
