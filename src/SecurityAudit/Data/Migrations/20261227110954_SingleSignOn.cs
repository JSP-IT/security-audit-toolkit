using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecurityAudit.Data.Migrations
{
    /// <inheritdoc />
    public partial class SingleSignOn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OidcSubject",
                table: "Users",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IdToken",
                table: "Sessions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SsoSessionId",
                table: "Sessions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SsoSubject",
                table: "Sessions",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_OidcSubject",
                table: "Users",
                column: "OidcSubject",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_SsoSessionId",
                table: "Sessions",
                column: "SsoSessionId");

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_SsoSubject",
                table: "Sessions",
                column: "SsoSubject");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_OidcSubject",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Sessions_SsoSessionId",
                table: "Sessions");

            migrationBuilder.DropIndex(
                name: "IX_Sessions_SsoSubject",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "OidcSubject",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "IdToken",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "SsoSessionId",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "SsoSubject",
                table: "Sessions");
        }
    }
}
