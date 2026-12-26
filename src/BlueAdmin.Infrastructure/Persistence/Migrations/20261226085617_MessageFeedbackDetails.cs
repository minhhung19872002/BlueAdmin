using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MessageFeedbackDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "feedback_comment",
                schema: "messages",
                table: "reads",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "not_relevant",
                schema: "messages",
                table: "reads",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "health_kinds",
                schema: "messages",
                table: "digest_prefs",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "feedback_comment",
                schema: "messages",
                table: "reads");

            migrationBuilder.DropColumn(
                name: "not_relevant",
                schema: "messages",
                table: "reads");

            migrationBuilder.DropColumn(
                name: "health_kinds",
                schema: "messages",
                table: "digest_prefs");
        }
    }
}
