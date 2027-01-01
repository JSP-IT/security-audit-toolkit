using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SecurityAudit.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeveralWebhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Webhooks_OrganizationId",
                table: "Webhooks");

            migrationBuilder.AddColumn<string>(
                name: "Name",
                table: "Webhooks",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Webhooks_OrganizationId",
                table: "Webhooks",
                column: "OrganizationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Webhooks_OrganizationId",
                table: "Webhooks");

            migrationBuilder.DropColumn(
                name: "Name",
                table: "Webhooks");

            migrationBuilder.CreateIndex(
                name: "IX_Webhooks_OrganizationId",
                table: "Webhooks",
                column: "OrganizationId",
                unique: true);
        }
    }
}
