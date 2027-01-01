using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Payments.Persistence.Migrations
{
    public partial class AddHostedPaymentReceiptMail : AddHostedInvoiceClosure
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(name: "ReceiptMailState", table: "Payments", type: "integer", nullable: true);
            migrationBuilder.AddColumn<string>(name: "ProtectedReceiptSnapshot", table: "Payments", type: "text", nullable: true);
            migrationBuilder.AddColumn<DateTime>(name: "ReceiptMailUpdatedAt", table: "Payments", type: "timestamp with time zone", nullable: true);
            migrationBuilder.AddColumn<string>(name: "ReceiptMailReason", table: "Payments", type: "character varying(100)", maxLength: 100, nullable: true);
            migrationBuilder.CreateIndex(name: "IX_Payments_ReceiptMailState_ReceiptMailUpdatedAt", table: "Payments",
                columns: new[] { "ReceiptMailState", "ReceiptMailUpdatedAt" }, filter: "\"ReceiptMailState\" IS NOT NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Payments_ReceiptMailState_ReceiptMailUpdatedAt", table: "Payments");
            migrationBuilder.DropColumn(name: "ReceiptMailState", table: "Payments");
            migrationBuilder.DropColumn(name: "ProtectedReceiptSnapshot", table: "Payments");
            migrationBuilder.DropColumn(name: "ReceiptMailUpdatedAt", table: "Payments");
            migrationBuilder.DropColumn(name: "ReceiptMailReason", table: "Payments");
        }
    }
}
