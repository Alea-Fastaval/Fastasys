using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Payments.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHostedInvoiceClosure : AddVerifiedHostedPaymentReconciliation
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ManualClosureReason",
                table: "Payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ManuallyClosedAt",
                table: "Payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ManuallyClosedBy",
                table: "Payments",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManualClosureReason",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ManuallyClosedAt",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ManuallyClosedBy",
                table: "Payments");
        }
    }
}
