using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Payments.Persistence.Migrations
{
    public partial class AdoptExistingBankPayments : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $payment$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228191346_TransferBankPaymentOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Payments.';
                    END IF;
                    PERFORM "Id", "ParticipantId", "FestivalYear", "NormalizedReference", "Amount", "BankFee", "RecordedBy", "RecordedAt", "ReversedAt", "ReversedBy" FROM "participant_bank_payments" LIMIT 0;
                END;
                $payment$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
