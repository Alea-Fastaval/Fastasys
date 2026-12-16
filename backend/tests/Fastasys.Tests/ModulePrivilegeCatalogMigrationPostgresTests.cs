using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class ModulePrivilegeCatalogMigrationPostgresTests
{
    [PostgresFact]
    public async Task UpgradeRegistersModulePrivilegesWithoutChangingExistingRoleAssignments()
    {
        const string previous = "20261215224757_AddRoomBookingAndAttachments";
        var ct = TestContext.Current.CancellationToken;
        await using var testDb = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(testDb.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous, ct);

        var existing = await db.Privileges.SingleAsync(privilege => privilege.Key == "room_view", ct);
        var role = new Role { Name = "Existing volunteer" };
        db.RolePrivileges.Add(new RolePrivilege { Role = role, Privilege = existing });
        await db.SaveChangesAsync(ct);
        var grantsBefore = await ReadGrantsAsync(db, ct);

        await migrator.MigrateAsync(cancellationToken: ct);

        var keys = new[]
        {
            "participant_view", "participant_edit", "activity_view", "activity_edit", "room_view", "room_edit",
            "food_view", "food_edit", "accounting_view", "accounting_edit", "hero_force_view", "hero_force_edit",
            "boardgame_view", "boardgame_edit", "boardgame_distribute_edit", "sales_outlet_view", "sales_outlet_edit",
            "annual_calendar_edit", "finance_receipt_manage", "activity_settings_edit",
        };
        var registered = await db.Privileges.AsNoTracking().Where(privilege => keys.Contains(privilege.Key)).ToArrayAsync(ct);
        Assert.Equal(keys.Order(), registered.Select(privilege => privilege.Key).Order());
        Assert.Equal(existing.Id, Assert.Single(registered, privilege => privilege.Key == existing.Key).Id);
        Assert.Equal(grantsBefore, await ReadGrantsAsync(db, ct));
        Assert.False(db.Database.HasPendingModelChanges());

        // Rollback/reapply is safe even if a role has since been given one of these rights.
        var newRight = Assert.Single(registered, privilege => privilege.Key == "annual_calendar_edit");
        db.RolePrivileges.Add(new RolePrivilege { RoleId = role.Id, PrivilegeId = newRight.Id });
        await db.SaveChangesAsync(ct);
        var grantsAfter = await ReadGrantsAsync(db, ct);
        await migrator.MigrateAsync(previous, ct);
        await migrator.MigrateAsync(cancellationToken: ct);
        Assert.Equal(grantsAfter, await ReadGrantsAsync(db, ct));
        Assert.Equal(newRight.Id, (await db.Privileges.AsNoTracking().SingleAsync(privilege => privilege.Key == newRight.Key, ct)).Id);
    }

    private static Task<(int RoleId, int PrivilegeId)[]> ReadGrantsAsync(FastasysDbContext db, CancellationToken ct) =>
        db.RolePrivileges.AsNoTracking().OrderBy(grant => grant.RoleId).ThenBy(grant => grant.PrivilegeId)
            .Select(grant => new ValueTuple<int, int>(grant.RoleId, grant.PrivilegeId)).ToArrayAsync(ct);
}
