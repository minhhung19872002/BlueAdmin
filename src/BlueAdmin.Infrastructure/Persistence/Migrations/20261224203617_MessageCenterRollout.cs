using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MessageCenterRollout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "rollout_end_at",
                schema: "messages",
                table: "posts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "rollout_start_at",
                schema: "messages",
                table: "posts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "origin",
                schema: "health",
                table: "incidents",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Platform");

            migrationBuilder.AddColumn<bool>(
                name: "data_privacy_emails",
                schema: "messages",
                table: "digest_prefs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "major_update_emails",
                schema: "messages",
                table: "digest_prefs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "notices_since",
                schema: "messages",
                table: "digest_prefs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "notified_posts",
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
                name: "rollout_end_at",
                schema: "messages",
                table: "posts");

            migrationBuilder.DropColumn(
                name: "rollout_start_at",
                schema: "messages",
                table: "posts");

            migrationBuilder.DropColumn(
                name: "origin",
                schema: "health",
                table: "incidents");

            migrationBuilder.DropColumn(
                name: "data_privacy_emails",
                schema: "messages",
                table: "digest_prefs");

            migrationBuilder.DropColumn(
                name: "major_update_emails",
                schema: "messages",
                table: "digest_prefs");

            migrationBuilder.DropColumn(
                name: "notices_since",
                schema: "messages",
                table: "digest_prefs");

            migrationBuilder.DropColumn(
                name: "notified_posts",
                schema: "messages",
                table: "digest_prefs");
        }
    }
}
