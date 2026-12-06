using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketTypeSignupFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AgeGroup",
                table: "ticket_types",
                type: "text",
                nullable: false,
                defaultValue: "All");

            migrationBuilder.AddColumn<bool>(
                name: "IsFastaFamily",
                table: "ticket_types",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsForAleaMembers",
                table: "ticket_types",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsForOrganizers",
                table: "ticket_types",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsOfferedInSignup",
                table: "ticket_types",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AgeGroup",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "IsFastaFamily",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "IsForAleaMembers",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "IsForOrganizers",
                table: "ticket_types");

            migrationBuilder.DropColumn(
                name: "IsOfferedInSignup",
                table: "ticket_types");
        }
    }
}
