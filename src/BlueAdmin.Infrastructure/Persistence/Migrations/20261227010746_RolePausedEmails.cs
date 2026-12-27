using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RolePausedEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "health_paused",
                schema: "messages",
                table: "digest_prefs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "messages_paused",
                schema: "messages",
                table: "digest_prefs",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "health_paused",
                schema: "messages",
                table: "digest_prefs");

            migrationBuilder.DropColumn(
                name: "messages_paused",
                schema: "messages",
                table: "digest_prefs");
        }
    }
}
