using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public class OrganizerAreaMigrationPostgresTests
{
    [PostgresFact]
    public async Task UpgradeAfterTheCalendarDeploymentPreservesPublishedEntriesAndAppliesFinance()
    {
        const string preCalendarMain = "20261212192731_LinkHeroForceAvailability";
        const string lastFinance = "20261214160318_AddScopedOrganizerBudgetAccess";
        const string calendar = "20261214181739_AddAnnualCalendar";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(preCalendarMain, ct);

        // Model main as deployed: the calendar migration is already recorded,
        // but the earlier-dated, unmerged finance migrations are not.
        var calendarSql = migrator.GenerateScript(lastFinance, calendar);
        await db.Database.ExecuteSqlRawAsync(calendarSql, ct);
        var entry = new AnnualCalendarEntry
        {
            Year = 2027,
            Category = "deadline",
            TitleDa = "Før økonomiopgraderingen",
            StartDate = new DateOnly(2027, 2, 1),
            IsPublic = true,
            Stamp = Guid.NewGuid(),
        };
        await using var calendarDb = new AnnualCalendarDbContext(database.CalendarOptions);
        calendarDb.AnnualCalendarEntries.Add(entry);
        await calendarDb.SaveChangesAsync(ct);
        Assert.Contains(calendar, await db.Database.GetAppliedMigrationsAsync(ct));
        Assert.Contains(lastFinance, await db.Database.GetPendingMigrationsAsync(ct));

        await migrator.MigrateAsync(cancellationToken: ct);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.FestivalBudgets.ToArrayAsync(ct));
        Assert.Empty(await db.FestivalReceipts.ToArrayAsync(ct));

        await calendarDb.Database.MigrateAsync(ct);
        Assert.Empty(await calendarDb.Database.GetPendingMigrationsAsync(ct));
        Assert.False(calendarDb.Database.HasPendingModelChanges());
        var preserved = await calendarDb.AnnualCalendarEntries.AsNoTracking().SingleAsync(ct);
        Assert.Equal(entry.Id, preserved.Id);
        Assert.Equal(entry.TitleDa, preserved.TitleDa);
        Assert.Equal(entry.Stamp, preserved.Stamp);
        Assert.True(preserved.IsPublic);
    }

    [PostgresFact]
    public async Task UpgradePreservesExistingAreasAndStoresEachFestivalYearSeparately()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261212192731_LinkHeroForceAvailability", ct);

        var existingId = OrganizerAreaIds.ScenarioAuthorId;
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
