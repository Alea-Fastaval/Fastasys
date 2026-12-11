using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class MakeSignupDatesEditable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "ConventionEnd",
                table: "signup_settings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ConventionStart",
                table: "signup_settings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DatesRevision",
                table: "signup_settings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "JuniorSignupStart",
                table: "signup_settings",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PayByDay",
                table: "signup_settings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SignupEnd",
                table: "signup_settings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "SignupStart",
                table: "signup_settings",
                type: "date",
                nullable: true);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConventionEnd",
                table: "signup_settings");

            migrationBuilder.DropColumn(
                name: "ConventionStart",
                table: "signup_settings");

            migrationBuilder.DropColumn(
                name: "DatesRevision",
                table: "signup_settings");

            migrationBuilder.DropColumn(
                name: "JuniorSignupStart",
                table: "signup_settings");

            migrationBuilder.DropColumn(
                name: "PayByDay",
                table: "signup_settings");

            migrationBuilder.DropColumn(
                name: "SignupEnd",
                table: "signup_settings");

            migrationBuilder.DropColumn(
                name: "SignupStart",
                table: "signup_settings");
        }
    }
}
