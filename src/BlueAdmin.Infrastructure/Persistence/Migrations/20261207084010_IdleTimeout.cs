using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IdleTimeout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "idle_timeout_minutes",
                schema: "prefs",
                table: "org_prefs",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "idle_timeout_minutes",
                schema: "prefs",
                table: "org_prefs");
        }
    }
}
