using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class HeroStaffingRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MeetingPlace",
                table: "HeroForceShifts",
                type: "character varying(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "StaffingRequestId",
                table: "HeroForceShifts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "UsesTaskStart",
                table: "HeroForceShifts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "HeroStaffingRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OrganizerAreaId = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    MeetingPlace = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    StartTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RequestedParticipants = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HeroStaffingRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HeroStaffingRequests_organizer_areas_OrganizerAreaId",
                        column: x => x.OrganizerAreaId,
                        principalTable: "organizer_areas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HeroForceShifts_StaffingRequestId",
                table: "HeroForceShifts",
                column: "StaffingRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_HeroStaffingRequests_OrganizerAreaId",
                table: "HeroStaffingRequests",
                column: "OrganizerAreaId");

            migrationBuilder.AddForeignKey(
                name: "FK_HeroForceShifts_HeroStaffingRequests_StaffingRequestId",
                table: "HeroForceShifts",
                column: "StaffingRequestId",
                principalTable: "HeroStaffingRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_HeroForceShifts_HeroStaffingRequests_StaffingRequestId",
                table: "HeroForceShifts");

            migrationBuilder.DropTable(
                name: "HeroStaffingRequests");

            migrationBuilder.DropIndex(
                name: "IX_HeroForceShifts_StaffingRequestId",
                table: "HeroForceShifts");

            migrationBuilder.DropColumn(
                name: "MeetingPlace",
                table: "HeroForceShifts");

            migrationBuilder.DropColumn(
                name: "StaffingRequestId",
                table: "HeroForceShifts");

            migrationBuilder.DropColumn(
                name: "UsesTaskStart",
                table: "HeroForceShifts");
        }
    }
}
