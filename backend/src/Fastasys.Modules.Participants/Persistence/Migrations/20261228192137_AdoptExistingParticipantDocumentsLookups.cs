using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Participants.Persistence.Migrations
{
    public partial class AdoptExistingParticipantDocumentsLookups : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $participants$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228192134_TransferParticipantDocumentsLookupsOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Participants.';
                    END IF;
                    PERFORM "Id", "Name", "Width", "Height", "Background" FROM "id_card_templates" LIMIT 0;
                    PERFORM "Id", "TemplateId", "Type", "DataSource" FROM "id_card_template_items" LIMIT 0;
                    PERFORM "ParticipantId", "Original", "Cropped", "UpdatedAt" FROM "participant_photos" LIMIT 0;
                    PERFORM "Id", "Name", "IdCardTemplateId" FROM "participant_categories" LIMIT 0;
                    PERFORM "Code", "NameDanish", "NameEnglish" FROM "countries" LIMIT 0;
                END;
                $participants$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
