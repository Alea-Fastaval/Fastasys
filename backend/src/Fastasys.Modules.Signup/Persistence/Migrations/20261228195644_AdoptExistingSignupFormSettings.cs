using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Signup.Persistence.Migrations
{
    public partial class AdoptExistingSignupFormSettings : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $signup$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228195642_TransferSignupFormSettingsOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Signup.';
                    END IF;
                    PERFORM "Id", "DatesRevision", "IsOpen", "SignupStartLocal", "JuniorSignupStart" FROM "signup_settings" LIMIT 0;
                    PERFORM "Key", "Definition", "Revision" FROM "signup_form_pages" LIMIT 0;
                    PERFORM "Key", "Definition", "Revision" FROM "signup_config_modules" LIMIT 0;
                END;
                $signup$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
