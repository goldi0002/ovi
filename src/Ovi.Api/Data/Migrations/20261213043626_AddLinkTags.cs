using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ovi.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLinkTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string[]>(
                name: "Tags",
                table: "Links",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]);

            migrationBuilder.CreateIndex(
                name: "IX_Links_Tags",
                table: "Links",
                column: "Tags")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Links_Tags_Count",
                table: "Links",
                sql: "cardinality(\"Tags\") <= 10");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Links_Tags",
                table: "Links");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Links_Tags_Count",
                table: "Links");

            migrationBuilder.DropColumn(
                name: "Tags",
                table: "Links");
        }
    }
}
