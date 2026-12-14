using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizerAreaAdministration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AreaEmail",
                table: "organizer_areas",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "organizer_areas",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Subcategory",
                table: "organizer_areas",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "organizer_area_years",
                columns: table => new
                {
                    AreaId = table.Column<int>(type: "integer", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    HagUserId = table.Column<int>(type: "integer", nullable: true),
                    LeadUserId = table.Column<int>(type: "integer", nullable: true),
                    HagName = table.Column<string>(type: "text", nullable: true),
                    LeadName = table.Column<string>(type: "text", nullable: true),
                    Notes = table.Column<string>(type: "text", nullable: true),
                    BudgetSubmitted = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organizer_area_years", x => new { x.AreaId, x.Year });
                    table.ForeignKey(
                        name: "FK_organizer_area_years_organizer_areas_AreaId",
                        column: x => x.AreaId,
                        principalTable: "organizer_areas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_organizer_area_years_users_HagUserId",
                        column: x => x.HagUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_organizer_area_years_users_LeadUserId",
                        column: x => x.LeadUserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_organizer_area_years_HagUserId",
                table: "organizer_area_years",
                column: "HagUserId");

            migrationBuilder.CreateIndex(
                name: "IX_organizer_area_years_LeadUserId",
                table: "organizer_area_years",
                column: "LeadUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "organizer_area_years");

            migrationBuilder.DropColumn(
                name: "AreaEmail",
                table: "organizer_areas");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "organizer_areas");

            migrationBuilder.DropColumn(
                name: "Subcategory",
                table: "organizer_areas");
        }
    }
}
