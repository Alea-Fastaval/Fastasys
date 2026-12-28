using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Payments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddVerifiedHostedPaymentReconciliation : AddParticipantCheckoutQueue
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExpectedAmountPaid",
                table: "Payments",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReconcileAfter",
                table: "Payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReconciliationReviewReason",
                table: "Payments",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SignupSubmissionId",
                table: "Payments",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_Status_ReconcileAfter",
                table: "Payments",
                columns: new[] { "Status", "ReconcileAfter" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_Status_ReconcileAfter",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ExpectedAmountPaid",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ReconcileAfter",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ReconciliationReviewReason",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "SignupSubmissionId",
                table: "Payments");
        }
    }
}
