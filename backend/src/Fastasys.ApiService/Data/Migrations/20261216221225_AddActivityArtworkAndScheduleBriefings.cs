using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddActivityArtworkAndScheduleBriefings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContentWarningsDanish",
                table: "activities",
                type: "character varying(1500)",
                maxLength: 1500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ContentWarningsEnglish",
                table: "activities",
                type: "character varying(1500)",
                maxLength: 1500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "BriefingRoomId",
                table: "schedule",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "BriefingStartTime",
                table: "schedule",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "activity_artwork",
                columns: table => new
                {
                    ActivityId = table.Column<int>(type: "integer", nullable: false),
                    AltText = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    IsPublic = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Width = table.Column<int>(type: "integer", nullable: false),
                    Height = table.Column<int>(type: "integer", nullable: false),
                    Bytes = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_activity_artwork", x => x.ActivityId);
                    table.ForeignKey(
                        name: "FK_activity_artwork_activities_ActivityId",
                        column: x => x.ActivityId,
                        principalTable: "activities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_schedule_BriefingRoomId",
                table: "schedule",
                column: "BriefingRoomId");

            migrationBuilder.AddForeignKey(
                name: "FK_schedule_Rooms_BriefingRoomId",
                table: "schedule",
                column: "BriefingRoomId",
                principalTable: "Rooms",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContentWarningsDanish",
                table: "activities");

            migrationBuilder.DropColumn(
                name: "ContentWarningsEnglish",
                table: "activities");

            migrationBuilder.DropForeignKey(
                name: "FK_schedule_Rooms_BriefingRoomId",
                table: "schedule");

            migrationBuilder.DropTable(
                name: "activity_artwork");

            migrationBuilder.DropIndex(
                name: "IX_schedule_BriefingRoomId",
                table: "schedule");

            migrationBuilder.DropColumn(
                name: "BriefingRoomId",
                table: "schedule");

            migrationBuilder.DropColumn(
                name: "BriefingStartTime",
                table: "schedule");
        }
    }
}
