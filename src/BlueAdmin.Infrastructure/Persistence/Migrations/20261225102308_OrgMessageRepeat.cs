using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrgMessageRepeat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "objective",
                schema: "messages",
                table: "org_messages",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "OTHER");

            migrationBuilder.AddColumn<int>(
                name: "repeat_days",
                schema: "messages",
                table: "org_messages",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_dismissed_at",
                schema: "messages",
                table: "org_message_receipts",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "objective",
                schema: "messages",
                table: "org_messages");

            migrationBuilder.DropColumn(
                name: "repeat_days",
                schema: "messages",
                table: "org_messages");

            migrationBuilder.DropColumn(
                name: "last_dismissed_at",
                schema: "messages",
                table: "org_message_receipts");
        }
    }
}
