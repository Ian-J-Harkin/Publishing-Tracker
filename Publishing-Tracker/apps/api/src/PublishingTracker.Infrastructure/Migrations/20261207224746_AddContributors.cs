using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PublishingTracker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddContributors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Contributors",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contributors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Contributors_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "BookContributors",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    BookId = table.Column<int>(type: "integer", nullable: false),
                    ContributorId = table.Column<int>(type: "integer", nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookContributors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BookContributors_Books_BookId",
                        column: x => x.BookId,
                        principalTable: "Books",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BookContributors_Contributors_ContributorId",
                        column: x => x.ContributorId,
                        principalTable: "Contributors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BookContributors_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BookContributors_BookId",
                table: "BookContributors",
                column: "BookId");

            migrationBuilder.CreateIndex(
                name: "IX_BookContributors_BookId_ContributorId_Role",
                table: "BookContributors",
                columns: new[] { "BookId", "ContributorId", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BookContributors_ContributorId",
                table: "BookContributors",
                column: "ContributorId");

            migrationBuilder.CreateIndex(
                name: "IX_BookContributors_TenantId",
                table: "BookContributors",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Contributors_TenantId",
                table: "Contributors",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_Contributors_TenantId_Name",
                table: "Contributors",
                columns: new[] { "TenantId", "Name" });

            // Optional backfill (Epic 1.2 AC): one Contributor + BookContributor(role=Author) per
            // existing Book.Author string value, best-effort since free text won't always map
            // cleanly to a person. Book.Author itself is untouched - this is additive only.
            migrationBuilder.Sql(@"
                INSERT INTO ""Contributors"" (""TenantId"", ""Name"")
                SELECT DISTINCT b.""TenantId"", b.""Author""
                FROM ""Books"" b
                WHERE NOT EXISTS (
                    SELECT 1 FROM ""Contributors"" c
                    WHERE c.""TenantId"" = b.""TenantId"" AND c.""Name"" = b.""Author""
                );
            ");

            migrationBuilder.Sql(@"
                INSERT INTO ""BookContributors"" (""TenantId"", ""BookId"", ""ContributorId"", ""Role"")
                SELECT b.""TenantId"", b.""Id"", c.""Id"", 'Author'
                FROM ""Books"" b
                JOIN ""Contributors"" c ON c.""TenantId"" = b.""TenantId"" AND c.""Name"" = b.""Author"";
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BookContributors");

            migrationBuilder.DropTable(
                name: "Contributors");
        }
    }
}
