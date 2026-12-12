using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizerDirectory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OrganizerTitle",
                table: "participants",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReportsToOrganizerId",
                table: "participants",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_participants_ReportsToOrganizerId",
                table: "participants",
                column: "ReportsToOrganizerId");

            migrationBuilder.AddForeignKey(
                name: "FK_participants_participants_ReportsToOrganizerId",
                table: "participants",
                column: "ReportsToOrganizerId",
                principalTable: "participants",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_participants_participants_ReportsToOrganizerId",
                table: "participants");

            migrationBuilder.DropIndex(
                name: "IX_participants_ReportsToOrganizerId",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "OrganizerTitle",
                table: "participants");

            migrationBuilder.DropColumn(
                name: "ReportsToOrganizerId",
                table: "participants");
        }
    }
}
