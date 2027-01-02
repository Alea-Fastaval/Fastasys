using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Modules.Signup.Persistence.Migrations;

[Migration("20270102153000_AddSignupDashboardInvalidation")]
public sealed class AddSignupDashboardInvalidation : AddSignupReviewContext
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE FUNCTION fastasys_dashboard_notify_signup() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            PERFORM pg_notify('fastasys_dashboard_changed', '');
            RETURN NULL;
        END;
        $$;
        CREATE TRIGGER fastasys_dashboard_changed AFTER INSERT OR UPDATE OR DELETE OR TRUNCATE ON "signup_settings"
            FOR EACH STATEMENT EXECUTE FUNCTION fastasys_dashboard_notify_signup();
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER fastasys_dashboard_changed ON "signup_settings";
        DROP FUNCTION fastasys_dashboard_notify_signup();
        """);
}
