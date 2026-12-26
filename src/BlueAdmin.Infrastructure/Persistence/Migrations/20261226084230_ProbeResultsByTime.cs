using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProbeResultsByTime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_probe_results_checked_at",
                schema: "health",
                table: "probe_results",
                column: "checked_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_probe_results_checked_at",
                schema: "health",
                table: "probe_results");
        }
    }
}
