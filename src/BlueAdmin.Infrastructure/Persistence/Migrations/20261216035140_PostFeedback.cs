using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlueAdmin.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PostFeedback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "helpful",
                schema: "messages",
                table: "reads",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "helpful",
                schema: "messages",
                table: "reads");
        }
    }
}
