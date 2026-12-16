using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.ApiService.Data.Migrations;

[DbContext(typeof(FastasysDbContext))]
[Migration("20261216210000_BackfillModulePrivilegeCatalog")]
public sealed class BackfillModulePrivilegeCatalog : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Production migrates without running the Development seeder. Backfill the keys the
        // supported modules use; leave existing names, role grants and memberships alone.
        migrationBuilder.Sql(
            """
            INSERT INTO privileges ("Name", "Key")
            SELECT entry.name, entry.key
            FROM (VALUES
                ('View Participant', 'participant_view'),
                ('Edit Participant', 'participant_edit'),
                ('View Activity', 'activity_view'),
                ('Edit Activity', 'activity_edit'),
                ('View Room', 'room_view'),
                ('Edit Room', 'room_edit'),
                ('Edit Venue Maps', 'room_map_edit'),
                ('View Food', 'food_view'),
                ('Edit Food', 'food_edit'),
                ('View Food Statistics', 'food_stats_view'),
                ('Distribute Food', 'food_distribute_edit'),
                ('Assign Food to Participant', 'food_participant_edit'),
                ('View Food marketplace', 'food_marketplace_view'),
                ('Edit Food marketplace', 'food_marketplace_edit'),
                ('View Budget and Accounting', 'accounting_view'),
                ('Edit Budget and accounting', 'accounting_edit'),
                ('View budget proposals for assigned areas', 'budget_area_view'),
                ('Edit proposals for assigned areas', 'budget_area_edit'),
                ('Approve festival budgets', 'budget_approve'),
                ('Manage festival receipts and expense claims', 'finance_receipt_manage'),
                ('View Payments For Participant', 'payment_participant_view'),
                ('Assign Payment to Participant', 'payment_participant_edit'),
                ('View Hero Force', 'hero_force_view'),
                ('Edit Hero Force', 'hero_force_edit'),
                ('Assign Hero Force to Participant', 'hero_force_participant_edit'),
                ('View Hero Force Assignments', 'hero_force_participant_list_view'),
                ('View Boardgames', 'boardgame_view'),
                ('Edit Boardgame', 'boardgame_edit'),
                ('Distribute Boardgame', 'boardgame_distribute_edit'),
                ('Edit Annual Calendar', 'annual_calendar_edit'),
                ('View Sales Outlets', 'sales_outlet_view'),
                ('Edit Sales Outlet Products', 'sales_outlet_edit')
            ) AS entry(name, key)
            WHERE NOT EXISTS (SELECT 1 FROM privileges AS p WHERE p."Key" = entry.key);
            """
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Retain catalog entries on rollback: administrators may already have assigned them to roles.
    }
}
