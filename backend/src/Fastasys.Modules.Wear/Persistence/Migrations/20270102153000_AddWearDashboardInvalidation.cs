using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Wear.Persistence.Migrations;

[Migration("20270102153000_AddWearDashboardInvalidation")]
public sealed class AddWearDashboardInvalidation : AdoptExistingWear
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION fastasys_dashboard_notify_wear() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            PERFORM pg_notify('fastasys_dashboard_changed', '');
            RETURN NULL;
        END;
        $$;
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "wear_types"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_wear();
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "wear_prices"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_wear();
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "participant_wear_orders"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_wear();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER fastasys_dashboard_changed ON "wear_types";
        DROP TRIGGER fastasys_dashboard_changed ON "wear_prices";
        DROP TRIGGER fastasys_dashboard_changed ON "participant_wear_orders";
        DROP FUNCTION fastasys_dashboard_notify_wear();
        """);
}
