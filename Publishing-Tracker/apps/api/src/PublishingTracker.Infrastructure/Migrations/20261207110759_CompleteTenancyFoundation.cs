using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PublishingTracker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CompleteTenancyFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // TenantRole has no FK and no cross-table backfill to do: every existing user is the
            // sole, founding member of their tenant, so a single constant default is correct.
            migrationBuilder.AddColumn<string>(
                name: "TenantRole",
                table: "Users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Admin");

            // Editions/PlatformEditionMetadata.TenantId: nullable first, backfilled from the
            // parent Book/Edition (which already carry TenantId), then tightened to NOT NULL -
            // the same additive-then-constrained pattern as the AddTenancyFoundation migration.
            // A one-step NOT NULL DEFAULT 0 would violate the FK added below against any
            // pre-existing row, since no Tenant has Id 0.
            migrationBuilder.AddColumn<int>(
                name: "TenantId",
                table: "Editions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TenantId",
                table: "PlatformEditionMetadata",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql(@"
                UPDATE ""Editions"" e SET ""TenantId"" = b.""TenantId""
                FROM ""Books"" b WHERE b.""Id"" = e.""BookId"";
            ");

            migrationBuilder.Sql(@"
                UPDATE ""PlatformEditionMetadata"" pm SET ""TenantId"" = e.""TenantId""
                FROM ""Editions"" e WHERE e.""Id"" = pm.""EditionId"";
            ");

            migrationBuilder.AlterColumn<int>(
                name: "TenantId",
                table: "Editions",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "TenantId",
                table: "PlatformEditionMetadata",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Editions_TenantId",
                table: "Editions",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformEditionMetadata_TenantId",
                table: "PlatformEditionMetadata",
                column: "TenantId");

            migrationBuilder.AddForeignKey(
                name: "FK_Editions_Tenants_TenantId",
                table: "Editions",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PlatformEditionMetadata_Tenants_TenantId",
                table: "PlatformEditionMetadata",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Editions_Tenants_TenantId",
                table: "Editions");

            migrationBuilder.DropForeignKey(
                name: "FK_PlatformEditionMetadata_Tenants_TenantId",
                table: "PlatformEditionMetadata");

            migrationBuilder.DropIndex(
                name: "IX_PlatformEditionMetadata_TenantId",
                table: "PlatformEditionMetadata");

            migrationBuilder.DropIndex(
                name: "IX_Editions_TenantId",
                table: "Editions");

            migrationBuilder.DropColumn(
                name: "TenantRole",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "PlatformEditionMetadata");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Editions");
        }
    }
}
