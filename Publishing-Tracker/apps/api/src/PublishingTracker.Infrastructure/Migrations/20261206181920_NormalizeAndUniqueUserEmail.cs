using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PublishingTracker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class NormalizeAndUniqueUserEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Users",
                type: "character varying(320)",
                maxLength: 320,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text");

            // Fail clearly rather than silently picking a winner if two existing rows would
            // collide once normalized - that needs a human decision, not an automatic merge.
            migrationBuilder.Sql(@"
                DO $$ BEGIN
                  IF EXISTS (SELECT lower(trim(""Email"")) FROM ""Users"" GROUP BY lower(trim(""Email"")) HAVING count(*) > 1) THEN
                    RAISE EXCEPTION 'Duplicate emails (case-insensitive) exist in ""Users""; resolve them before applying NormalizeAndUniqueUserEmail.';
                  END IF;
                END $$;
            ");

            migrationBuilder.Sql(@"UPDATE ""Users"" SET ""Email"" = lower(trim(""Email""));");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Email",
                table: "Users",
                column: "Email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Email",
                table: "Users");

            migrationBuilder.AlterColumn<string>(
                name: "Email",
                table: "Users",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(320)",
                oldMaxLength: 320);
        }
    }
}
