using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PublishingTracker.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchReviewQueueItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MatchReviewQueueItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<int>(type: "integer", nullable: false),
                    RevenueEventId = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ResolvedEditionId = table.Column<int>(type: "integer", nullable: true),
                    ResolvedByUserId = table.Column<int>(type: "integer", nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchReviewQueueItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchReviewQueueItems_Editions_ResolvedEditionId",
                        column: x => x.ResolvedEditionId,
                        principalTable: "Editions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchReviewQueueItems_RevenueEvents_RevenueEventId",
                        column: x => x.RevenueEventId,
                        principalTable: "RevenueEvents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchReviewQueueItems_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchReviewQueueItems_Users_ResolvedByUserId",
                        column: x => x.ResolvedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviewQueueItems_ResolvedByUserId",
                table: "MatchReviewQueueItems",
                column: "ResolvedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviewQueueItems_ResolvedEditionId",
                table: "MatchReviewQueueItems",
                column: "ResolvedEditionId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviewQueueItems_RevenueEventId",
                table: "MatchReviewQueueItems",
                column: "RevenueEventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviewQueueItems_TenantId",
                table: "MatchReviewQueueItems",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviewQueueItems_TenantId_Status",
                table: "MatchReviewQueueItems",
                columns: new[] { "TenantId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatchReviewQueueItems");
        }
    }
}
