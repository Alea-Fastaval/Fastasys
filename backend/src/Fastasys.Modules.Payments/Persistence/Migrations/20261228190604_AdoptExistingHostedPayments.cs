using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Payments.Persistence.Migrations
{
    public partial class AdoptExistingHostedPayments : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $payment$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228190601_TransferHostedPaymentOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Payments.';
                    END IF;
                    PERFORM "Id", "ParticipantId", "Amount", "TransactionId", "PaymentProvider", "ProviderAccountReference", "ProviderMemberId", "ProviderInvoiceId", "Status" FROM "Payments" LIMIT 0;
                END;
                $payment$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
