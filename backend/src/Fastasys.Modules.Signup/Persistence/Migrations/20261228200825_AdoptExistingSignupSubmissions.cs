using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Signup.Persistence.Migrations
{
    public partial class AdoptExistingSignupSubmissions : AdoptExistingSignupFormSettings
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $signup$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228200823_TransferSignupSubmissionOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Signup submissions.';
                    END IF;
                    PERFORM "Id", "Token", "Data", "ReviewedTotal", "ReviewedPaid", "ParticipantId", "ConfirmedAt" FROM "signup_submissions" LIMIT 0;
                    PERFORM "SignupSubmissionId", "TemplateKey", "Language", "Kind", "RecordedAt", "State" FROM "signup_confirmation_mail_intents" LIMIT 0;
                END;
                $signup$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
