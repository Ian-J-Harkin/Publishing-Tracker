using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PublishingTracker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class BackfillRevenueEventFxAndUnitsFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "UnitsRefunded",
                table: "RevenueEvents",
                newName: "UnitsReturned");

            migrationBuilder.RenameColumn(
                name: "Amount",
                table: "RevenueEvents",
                newName: "NetReceiptsOriginalCurrency");

            migrationBuilder.AddColumn<string>(
                name: "AmountType",
                table: "RevenueEvents",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "Net");

            migrationBuilder.AddColumn<decimal>(
                name: "FxRateApplied",
                table: "RevenueEvents",
                type: "numeric(18,6)",
                nullable: false,
                defaultValue: 1.0m);

            migrationBuilder.AddColumn<string>(
                name: "FxSource",
                table: "RevenueEvents",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "ECBProvisional");

            migrationBuilder.AddColumn<int>(
                name: "UnitsFree",
                table: "RevenueEvents",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AmountType",
                table: "RevenueEvents");

            migrationBuilder.DropColumn(
                name: "FxRateApplied",
                table: "RevenueEvents");

            migrationBuilder.DropColumn(
                name: "FxSource",
                table: "RevenueEvents");

            migrationBuilder.DropColumn(
                name: "UnitsFree",
                table: "RevenueEvents");

            migrationBuilder.RenameColumn(
                name: "UnitsReturned",
                table: "RevenueEvents",
                newName: "UnitsRefunded");

            migrationBuilder.RenameColumn(
                name: "NetReceiptsOriginalCurrency",
                table: "RevenueEvents",
                newName: "Amount");
        }
    }
}
