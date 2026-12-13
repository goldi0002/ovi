using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ovi.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLinkMaxClicks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxClicks",
                table: "Links",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Uses",
                table: "Links",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxClicks",
                table: "Links");

            migrationBuilder.DropColumn(
                name: "Uses",
                table: "Links");
        }
    }
}
