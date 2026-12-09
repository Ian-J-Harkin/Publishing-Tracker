using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PublishingTracker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTenancyFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Tenants table first - needed before the backfill below and the FKs at the end.
            migrationBuilder.CreateTable(
                name: "Tenants",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tenants", x => x.Id);
                });

            // 2. Add TenantId as nullable for now; backfilled below, then tightened to NOT NULL -
            // a NOT NULL column with a 0 default would fail its own FK immediately, since no
            // Tenant with Id = 0 exists.
            migrationBuilder.AddColumn<int>(name: "TenantId", table: "Users", type: "integer", nullable: true);
            migrationBuilder.AddColumn<int>(name: "TenantId", table: "Books", type: "integer", nullable: true);
            migrationBuilder.AddColumn<int>(name: "TenantId", table: "ImportJobs", type: "integer", nullable: true);

            // 3. Backfill: one personal tenant per existing user (foundation model - every user
            // starts as the sole member of their own tenant; multiple users sharing a tenant is
            // schema-ready but not exposed by any flow yet). A temporary, model-invisible column
            // on Tenants correlates each new tenant back to the user it was created for, since
            // Tenant has no natural key to join on; it is dropped again at the end of this step.
            migrationBuilder.Sql(@"ALTER TABLE ""Tenants"" ADD COLUMN ""_SeedUserId"" integer;");

            migrationBuilder.Sql(@"
                INSERT INTO ""Tenants"" (""Name"", ""CreatedAt"", ""_SeedUserId"")
                SELECT ""Email"" || '''s Workspace', now(), ""Id""
                FROM ""Users"";
            ");

            migrationBuilder.Sql(@"
                UPDATE ""Users"" u SET ""TenantId"" = t.""Id""
                FROM ""Tenants"" t WHERE t.""_SeedUserId"" = u.""Id"";
            ");

            migrationBuilder.Sql(@"
                UPDATE ""Books"" b SET ""TenantId"" = t.""Id""
                FROM ""Tenants"" t WHERE t.""_SeedUserId"" = b.""UserId"";
            ");

            migrationBuilder.Sql(@"
                UPDATE ""ImportJobs"" j SET ""TenantId"" = t.""Id""
                FROM ""Tenants"" t WHERE t.""_SeedUserId"" = j.""UserId"";
            ");

            migrationBuilder.Sql(@"ALTER TABLE ""Tenants"" DROP COLUMN ""_SeedUserId"";");

            // 4. Every row now has a tenant (or there were no rows to begin with) - enforce NOT NULL.
            migrationBuilder.AlterColumn<int>(name: "TenantId", table: "Users", type: "integer", nullable: false, oldClrType: typeof(int), oldType: "integer", oldNullable: true);
            migrationBuilder.AlterColumn<int>(name: "TenantId", table: "Books", type: "integer", nullable: false, oldClrType: typeof(int), oldType: "integer", oldNullable: true);
            migrationBuilder.AlterColumn<int>(name: "TenantId", table: "ImportJobs", type: "integer", nullable: false, oldClrType: typeof(int), oldType: "integer", oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_TenantId",
                table: "Users",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_ImportJobs_TenantId",
                table: "ImportJobs",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Books_TenantId",
                table: "Books",
                column: "TenantId");

            migrationBuilder.AddForeignKey(
                name: "FK_Books_Tenants_TenantId",
                table: "Books",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ImportJobs_Tenants_TenantId",
                table: "ImportJobs",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Tenants_TenantId",
                table: "Users",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Books_Tenants_TenantId",
                table: "Books");

            migrationBuilder.DropForeignKey(
                name: "FK_ImportJobs_Tenants_TenantId",
                table: "ImportJobs");

            migrationBuilder.DropForeignKey(
                name: "FK_Users_Tenants_TenantId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "Tenants");

            migrationBuilder.DropIndex(
                name: "IX_Users_TenantId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_ImportJobs_TenantId",
                table: "ImportJobs");

            migrationBuilder.DropIndex(
                name: "IX_Books_TenantId",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "ImportJobs");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Books");
        }
    }
}
