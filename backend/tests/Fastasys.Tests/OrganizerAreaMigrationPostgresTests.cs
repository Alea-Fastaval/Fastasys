using Fastasys.Modules.Finance.Persistence;
using Fastasys.Modules.OrganizerAreas.Persistence;
using OrganizerArea = Fastasys.Modules.OrganizerAreas.Persistence.OrganizerArea;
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
        await using var financeDb = new FinanceDbContext(database.FinanceOptions);
        Assert.Empty(await financeDb.FestivalBudgets.ToArrayAsync(ct));
        Assert.Empty(await financeDb.FestivalReceipts.ToArrayAsync(ct));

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

        const string previousOwnership = "20261228144132_TransferVotingOwnership";
        await migrator.MigrateAsync(previousOwnership, ct);
        var tableIds = await TableIdentities();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO organizer_area_years ("AreaId", "Year", "BudgetSubmitted") VALUES ({existingId}, 2027, FALSE)""", ct);
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO organizer_area_assignments ("AreaId", "Year", "Name", "IsHagContact", "IsOrganizer") VALUES ({existingId}, 2027, 'Existing contact', FALSE, FALSE)""", ct);

        await using var areaDb = new OrganizerAreasDbContext(database.OrganizerAreasOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => areaDb.Database.MigrateAsync(ct));
        await migrator.MigrateAsync(cancellationToken: ct);
        await areaDb.Database.MigrateAsync(ct);
        Assert.False(areaDb.Database.HasPendingModelChanges());
        Assert.Equal(tableIds, await TableIdentities());
        Assert.Equal("Existing contact", await areaDb.OrganizerAreaYears.Where(row => row.AreaId == existingId)
            .SelectMany(row => row.Contacts).Select(contact => contact.Name).SingleAsync(ct));
        var original = await areaDb.OrganizerAreas.SingleAsync(a => a.Id == existingId, ct);
        Assert.Equal(existingName, original.NameDanish);
        Assert.False(original.IsArchived);

        var area = new OrganizerArea { NameDanish = "Testområde" };
        areaDb.OrganizerAreas.Add(area);
        await areaDb.SaveChangesAsync(ct);
        areaDb.OrganizerAreaYears.AddRange(
            new OrganizerAreaYear { AreaId = area.Id, Year = 2027, Contacts = { new OrganizerAreaAssignment { Name = "Første år" } } },
            new OrganizerAreaYear { AreaId = area.Id, Year = 2028, Contacts = { new OrganizerAreaAssignment { Name = "Andet år" } } }
        );
        await areaDb.SaveChangesAsync(ct);
        Assert.Equal(
            new[] { "Første år", "Andet år" },
            await areaDb.OrganizerAreaYears.Where(a => a.AreaId == area.Id)
                .SelectMany(a => a.Contacts.Select(contact => new { a.Year, contact.Name }))
                .OrderBy(row => row.Year).Select(row => row.Name).ToArrayAsync(ct)
        );
        Assert.Equal("Testområde", await db.OrganizerAreas.Where(row => row.Id == area.Id).Select(row => row.NameDanish).SingleAsync(ct));
        await areaDb.GetService<IMigrator>().MigrateAsync("0", ct);
        await migrator.MigrateAsync(previousOwnership, ct);
        Assert.Equal(tableIds, await TableIdentities());
        Assert.Equal(2, await areaDb.OrganizerAreaYears.CountAsync(row => row.AreaId == area.Id, ct));

        Task<long[]> TableIdentities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('organizer_areas', 'organizer_area_years', 'organizer_area_assignments') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
