using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20270101124000_AddScopedActivityPrivileges")]
public sealed class AddScopedActivityPrivileges : TransferSignupSubmissionOwnership
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            INSERT INTO privileges ("Name", "Key")
            SELECT rights.name, rights.key
            FROM (VALUES
                ('View Scenario activities', 'activity_scenario_view'),
                ('Manage Scenario activities', 'activity_scenario_manage'),
                ('View FastaQuest activities', 'activity_quest_view'),
                ('Manage FastaQuest activities', 'activity_quest_manage'),
                ('View BoardGame activities', 'activity_boardgame_view'),
                ('Manage BoardGame activities', 'activity_boardgame_manage'),
                ('View Junior activities', 'activity_junior_view'),
                ('Manage Junior activities', 'activity_junior_manage')
            ) AS rights(name, key)
            WHERE NOT EXISTS (SELECT 1 FROM privileges WHERE "Key" = rights.key);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Retain grants which administrators may already have assigned on rollback.
    }
}
