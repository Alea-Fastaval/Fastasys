using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFestivalBudgets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "festival_budgets",
                columns: table => new
                {
                    Year = table.Column<int>(type: "integer", nullable: false),
                    ScopeId = table.Column<int>(type: "integer", nullable: false),
                    AreaId = table.Column<int>(type: "integer", nullable: true),
                    Stamp = table.Column<Guid>(type: "uuid", nullable: false),
                    Stage = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    WorkingLines = table.Column<string>(type: "text", nullable: false),
                    ApprovedRevision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_festival_budgets", x => new { x.Year, x.ScopeId });
                    table.CheckConstraint("CK_festival_budgets_scope", "(\"ScopeId\" = 0 AND \"AreaId\" IS NULL) OR (\"ScopeId\" > 0 AND \"AreaId\" IS NOT NULL AND \"ScopeId\" = \"AreaId\")");
                    table.ForeignKey(
                        name: "FK_festival_budgets_organizer_areas_AreaId",
                        column: x => x.AreaId,
                        principalTable: "organizer_areas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "festival_budget_revisions",
                columns: table => new
                {
                    Year = table.Column<int>(type: "integer", nullable: false),
                    ScopeId = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false),
                    Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Lines = table.Column<string>(type: "text", nullable: false),
                    ActorId = table.Column<int>(type: "integer", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_festival_budget_revisions", x => new { x.Year, x.ScopeId, x.Number });
                    table.ForeignKey(
                        name: "FK_festival_budget_revisions_festival_budgets_Year_ScopeId",
                        columns: x => new { x.Year, x.ScopeId },
                        principalTable: "festival_budgets",
                        principalColumns: new[] { "Year", "ScopeId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_festival_budgets_AreaId",
                table: "festival_budgets",
                column: "AreaId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "festival_budget_revisions");

            migrationBuilder.DropTable(
                name: "festival_budgets");
        }
    }
}
