using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PublishingTracker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRevenueEventMatchedEdition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MatchedEditionId",
                table: "RevenueEvents",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_RevenueEvents_MatchedEditionId",
                table: "RevenueEvents",
                column: "MatchedEditionId");

            migrationBuilder.AddForeignKey(
                name: "FK_RevenueEvents_Editions_MatchedEditionId",
                table: "RevenueEvents",
                column: "MatchedEditionId",
                principalTable: "Editions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RevenueEvents_Editions_MatchedEditionId",
                table: "RevenueEvents");

            migrationBuilder.DropIndex(
                name: "IX_RevenueEvents_MatchedEditionId",
                table: "RevenueEvents");

            migrationBuilder.DropColumn(
                name: "MatchedEditionId",
                table: "RevenueEvents");
        }
    }
}
