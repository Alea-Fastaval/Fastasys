using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddParticipantSignupColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedPasswordAttempts",
                table: "participants",
                type: "integer",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<DateTime>(
                name: "GdprAcceptedAt",
                table: "participants",
                type: "timestamp with time zone",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "KnowsFastavalFrom",
                table: "participants",
                type: "integer",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<decimal>(
                name: "OriginalPrice",
                table: "participants",
                type: "numeric",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "PasswordHash",
                table: "participants",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true
            );

            migrationBuilder.AddColumn<DateTime>(
                name: "PasswordLockedUntil",
                table: "participants",
                type: "timestamp with time zone",
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "FailedPasswordAttempts", table: "participants");

            migrationBuilder.DropColumn(name: "GdprAcceptedAt", table: "participants");

            migrationBuilder.DropColumn(name: "KnowsFastavalFrom", table: "participants");

            migrationBuilder.DropColumn(name: "OriginalPrice", table: "participants");

            migrationBuilder.DropColumn(name: "PasswordHash", table: "participants");

            migrationBuilder.DropColumn(name: "PasswordLockedUntil", table: "participants");
        }
    }
}
