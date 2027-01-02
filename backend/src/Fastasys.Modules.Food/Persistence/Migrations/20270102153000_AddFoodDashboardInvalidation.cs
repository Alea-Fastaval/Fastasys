using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Food.Persistence.Migrations;

[Migration("20270102153000_AddFoodDashboardInvalidation")]
public sealed class AddFoodDashboardInvalidation : AddFoodSignupPublicationAndDescriptions
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION fastasys_dashboard_notify_food() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            PERFORM pg_notify('fastasys_dashboard_changed', '');
            RETURN NULL;
        END;
        $$;
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "FoodTypes"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_food();
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "ParticipantFoods"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_food();
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "FoodHandouts"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_food();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER fastasys_dashboard_changed ON "FoodTypes";
        DROP TRIGGER fastasys_dashboard_changed ON "ParticipantFoods";
        DROP TRIGGER fastasys_dashboard_changed ON "FoodHandouts";
        DROP FUNCTION fastasys_dashboard_notify_food();
        """);
}
