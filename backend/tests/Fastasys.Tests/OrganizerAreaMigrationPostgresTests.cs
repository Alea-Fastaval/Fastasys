using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public class OrganizerAreaMigrationPostgresTests
{
    [PostgresFact]
    public async Task UpgradePreservesExistingAreasAndStoresEachFestivalYearSeparately()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new InfosysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261212192731_LinkHeroForceAvailability", ct);

        var existingId = OrganizerArea.ScenarioAuthorId;
        // The entity's new fields do not exist on the old schema.
        var existingName = await db.Database.SqlQueryRaw<string>(
            """SELECT "NameDanish" AS "Value" FROM organizer_areas WHERE "Id" = {0}""", existingId
        ).SingleAsync(ct);

        await migrator.MigrateAsync(cancellationToken: ct);

        var original = await db.OrganizerAreas.SingleAsync(a => a.Id == existingId, ct);
        Assert.Equal(existingName, original.NameDanish);
        Assert.False(original.IsArchived);

        var area = new OrganizerArea { NameDanish = "Testområde" };
        db.OrganizerAreas.Add(area);
        await db.SaveChangesAsync(ct);
        db.OrganizerAreaYears.AddRange(
            new OrganizerAreaYear { AreaId = area.Id, Year = 2027, Contacts = { new OrganizerAreaAssignment { Name = "Første år" } } },
            new OrganizerAreaYear { AreaId = area.Id, Year = 2028, Contacts = { new OrganizerAreaAssignment { Name = "Andet år" } } }
        );
        await db.SaveChangesAsync(ct);
        Assert.Equal(
            new[] { "Første år", "Andet år" },
            await db.OrganizerAreaYears.Where(a => a.AreaId == area.Id)
                .SelectMany(a => a.Contacts.Select(contact => new { a.Year, contact.Name }))
                .OrderBy(row => row.Year).Select(row => row.Name).ToArrayAsync(ct)
        );
    }
}
