using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Participants.Persistence.Migrations;

[Migration("20270102153000_AddParticipantsDashboardInvalidation")]
public sealed class AddParticipantsDashboardInvalidation : AddParticipantSignupAccess
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION fastasys_dashboard_notify_participants() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            PERFORM pg_notify('fastasys_dashboard_changed', '');
            RETURN NULL;
        END;
        $$;
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "participants"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_participants();
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "participant_categories"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_participants();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER fastasys_dashboard_changed ON "participants";
        DROP TRIGGER fastasys_dashboard_changed ON "participant_categories";
        DROP FUNCTION fastasys_dashboard_notify_participants();
        """);
}
