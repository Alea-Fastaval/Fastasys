using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.ApiService.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHostedPaymentReferences : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ProviderAccountReference",
                table: "Payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderInvoiceId",
                table: "Payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderMemberId",
                table: "Payments",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ParticipantId_PaymentProvider",
                table: "Payments",
                columns: new[] { "ParticipantId", "PaymentProvider" },
                unique: true,
                filter: "\"PaymentProvider\" = 'ForeningLet' AND \"Status\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ProviderAccountInvoice",
                table: "Payments",
                columns: new[] { "PaymentProvider", "ProviderAccountReference", "ProviderInvoiceId" },
                unique: true,
                filter: "\"ProviderInvoiceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_TransactionId",
                table: "Payments",
                column: "TransactionId",
                unique: true,
                filter: "\"PaymentProvider\" = 'ForeningLet'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Payments_ParticipantId_PaymentProvider",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_Payments_ProviderAccountInvoice",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_Payments_TransactionId",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ProviderAccountReference",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ProviderInvoiceId",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ProviderMemberId",
                table: "Payments");
        }
    }
}
