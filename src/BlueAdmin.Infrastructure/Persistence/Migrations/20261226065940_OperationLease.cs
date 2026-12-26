using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OperationLease : Migration
    {
        // xmin is PostgreSQL's own column on every row: the model names it, nothing is added.
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "fingerprint",
                schema: "ops",
                table: "operations",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "heartbeat_at",
                schema: "ops",
                table: "operations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "running_key",
                schema: "ops",
                table: "operations",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_operations_tenant_id_running_key",
                schema: "ops",
                table: "operations",
                columns: new[] { "tenant_id", "running_key" },
                unique: true,
                filter: "state IN ('Queued', 'Running')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_operations_tenant_id_running_key",
                schema: "ops",
                table: "operations");

            migrationBuilder.DropColumn(
                name: "fingerprint",
                schema: "ops",
                table: "operations");

            migrationBuilder.DropColumn(
                name: "heartbeat_at",
                schema: "ops",
                table: "operations");

            migrationBuilder.DropColumn(
                name: "running_key",
                schema: "ops",
                table: "operations");
        }
    }
}
