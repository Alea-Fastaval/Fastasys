using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Payments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersistHostedCheckoutPreparation : AdoptExistingBankPayments
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_ParticipantId_PaymentProvider",
                table: "Payments");

            migrationBuilder.AddColumn<int>(
                name: "CheckoutStage",
                table: "Payments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "CheckoutVerifiedAt",
                table: "Payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProtectedCheckoutUrl",
                table: "Payments",
                type: "character varying(4096)",
                maxLength: 4096,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ParticipantId_ActiveHosted",
                table: "Payments",
                column: "ParticipantId",
                unique: true,
                filter: "\"Status\" = 0 AND (\"ProviderAccountReference\" IS NOT NULL OR \"PaymentProvider\" IN ('ForeningLet', 'GoMember'))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_ParticipantId_ActiveHosted",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "CheckoutStage",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "CheckoutVerifiedAt",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ProtectedCheckoutUrl",
                table: "Payments");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ParticipantId_PaymentProvider",
                table: "Payments",
                columns: new[] { "ParticipantId", "PaymentProvider" },
                unique: true,
                filter: "\"PaymentProvider\" = 'ForeningLet' AND \"Status\" = 0");
        }
    }
}
