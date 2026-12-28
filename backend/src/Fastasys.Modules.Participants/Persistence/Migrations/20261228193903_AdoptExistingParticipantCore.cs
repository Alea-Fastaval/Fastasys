using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Participants.Persistence.Migrations
{
    public partial class AdoptExistingParticipantCore : AdoptExistingParticipantDocumentsLookups
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $participants$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228193900_TransferParticipantCoreOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Participants.';
                    END IF;
                    PERFORM "Id", "CategoryId", "CountryCode", "FirstName", "LastName", "AmountPaid", "CheckedInAt", "PasswordHash", "FailedPasswordAttempts" FROM "participants" LIMIT 0;
                END;
                $participants$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
