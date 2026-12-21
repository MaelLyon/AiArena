using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiArena.Orchestration.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeatBehaviorVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BehaviorVersion",
                table: "Seats",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BehaviorVersion",
                table: "Seats");
        }
    }
}
