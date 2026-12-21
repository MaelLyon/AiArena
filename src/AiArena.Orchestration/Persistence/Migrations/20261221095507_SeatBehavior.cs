using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AiArena.Orchestration.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeatBehavior : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BehaviorJson",
                table: "Seats",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BehaviorJson",
                table: "Seats");
        }
    }
}
