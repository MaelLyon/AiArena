using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiArena.Orchestration.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BettorResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BettorResults",
                columns: table => new
                {
                    PredictionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Login = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MatchNumber = table.Column<long>(type: "bigint", nullable: false),
                    OutcomeId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Won = table.Column<bool>(type: "boolean", nullable: false),
                    PointsUsed = table.Column<long>(type: "bigint", nullable: false),
                    PointsWon = table.Column<long>(type: "bigint", nullable: false),
                    SettledAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BettorResults", x => new { x.PredictionId, x.UserId });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BettorResults_SettledAt",
                table: "BettorResults",
                column: "SettledAt");

            migrationBuilder.CreateIndex(
                name: "IX_BettorResults_UserId",
                table: "BettorResults",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BettorResults");
        }
    }
}
