using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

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
                });

            migrationBuilder.CreateTable(
                name: "organizer_area_assignments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AreaId = table.Column<int>(type: "integer", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    IsHagContact = table.Column<bool>(type: "boolean", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organizer_area_assignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_organizer_area_assignments_organizer_area_years_AreaId_Year",
                        columns: x => new { x.AreaId, x.Year },
                        principalTable: "organizer_area_years",
                        principalColumns: new[] { "AreaId", "Year" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_organizer_area_assignments_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_organizer_area_assignments_AreaId_Year",
                table: "organizer_area_assignments",
                columns: new[] { "AreaId", "Year" });

            migrationBuilder.CreateIndex(
                name: "IX_organizer_area_assignments_UserId",
                table: "organizer_area_assignments",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "organizer_area_assignments");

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
