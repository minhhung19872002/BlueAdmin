using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NavPinnedOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "nav_pinned_only",
                schema: "prefs",
                table: "user_prefs",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "nav_pinned_only",
                schema: "prefs",
                table: "user_prefs");
        }
    }
}
