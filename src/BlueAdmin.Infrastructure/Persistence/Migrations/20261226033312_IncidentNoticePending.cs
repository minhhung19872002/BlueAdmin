using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IncidentNoticePending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "notice_pending",
                schema: "health",
                table: "incidents",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Already scheduled ones get their emails too; those already visible stay as they are, so nothing old is sent.
            migrationBuilder.Sql("UPDATE health.incidents SET notice_pending = true WHERE publish_at > now() AND deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "notice_pending",
                schema: "health",
                table: "incidents");
        }
    }
}
