using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fastasys.Modules.Communications.Persistence.Migrations
{
    public partial class AdoptExistingCommunications : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $communications$
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM "__EFMigrationsHistory"
                        WHERE "MigrationId" = '20261228140043_TransferCommunicationsOwnership'
                    ) THEN
                        RAISE EXCEPTION 'Apply the legacy Fastasys migrations before Communications.';
                    END IF;

                    PERFORM "Key", "Language", "Subject", "Body", "Revision" FROM email_template_overrides LIMIT 0;
                    PERFORM "Id", "Subject", "Body", "CreatedAt", "SentAt", "RecipientCount" FROM "Newsletters" LIMIT 0;
                    PERFORM "Id", "PhoneNumber", "Message", "SentAt", "Success", "ErrorMessage" FROM "SmsLogs" LIMIT 0;
                    PERFORM "Id", "Title", "Description", "Status", "CreatedById", "CreatedAt", "ResolvedAt" FROM "Tickets" LIMIT 0;
                    PERFORM "Id", "TicketId", "UserId", "Content", "CreatedAt" FROM "TicketMessages" LIMIT 0;
                END;
                $communications$;
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The original API migration history created the physical tables.
        }
    }
}
