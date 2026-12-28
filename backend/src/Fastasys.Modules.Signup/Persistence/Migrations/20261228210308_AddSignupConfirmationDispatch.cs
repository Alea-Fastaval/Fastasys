using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Signup.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSignupConfirmationDispatch : AdoptExistingSignupSubmissions
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "signup_confirmation_mail_intents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "DeliveredAt",
                table: "signup_confirmation_mail_intents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DispatchLeaseId",
                table: "signup_confirmation_mail_intents",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DispatchStartedAt",
                table: "signup_confirmation_mail_intents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "signup_confirmation_mail_intents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedSnapshot",
                table: "signup_confirmation_mail_intents",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_signup_confirmation_mail_intents_State_RecordedAt",
                table: "signup_confirmation_mail_intents",
                columns: new[] { "State", "RecordedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_signup_confirmation_mail_intents_State_RecordedAt",
                table: "signup_confirmation_mail_intents");

            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "signup_confirmation_mail_intents");

            migrationBuilder.DropColumn(
                name: "DeliveredAt",
                table: "signup_confirmation_mail_intents");

            migrationBuilder.DropColumn(
                name: "DispatchLeaseId",
                table: "signup_confirmation_mail_intents");

            migrationBuilder.DropColumn(
                name: "DispatchStartedAt",
                table: "signup_confirmation_mail_intents");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "signup_confirmation_mail_intents");

            migrationBuilder.DropColumn(
                name: "ProtectedSnapshot",
                table: "signup_confirmation_mail_intents");
        }
    }
}
