using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ovi.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUserLogins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_Provider_ProviderKey",
                table: "Users");

            migrationBuilder.CreateTable(
                name: "UserLogins",
                columns: table => new
                {
                    Provider = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ProviderKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    EmailVerified = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserLogins", x => new { x.Provider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_UserLogins_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Every account so far has exactly one way in. Accounts of the same person are merged later, at their next sign-in.
            migrationBuilder.Sql("""
                INSERT INTO "UserLogins" ("Provider", "ProviderKey", "UserId", "Email", "EmailVerified")
                SELECT "Provider", "ProviderKey", "Id", lower("Email"), "EmailVerified" FROM "Users";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Users_Provider_ProviderKey",
                table: "Users",
                columns: new[] { "Provider", "ProviderKey" });

            migrationBuilder.CreateIndex(
                name: "IX_UserLogins_Email",
                table: "UserLogins",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_UserLogins_UserId",
                table: "UserLogins",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "UserLogins");

            migrationBuilder.DropIndex(
                name: "IX_Users_Provider_ProviderKey",
                table: "Users");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Provider_ProviderKey",
                table: "Users",
                columns: new[] { "Provider", "ProviderKey" },
                unique: true);
        }
    }
}
