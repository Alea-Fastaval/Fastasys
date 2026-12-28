using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using HeroDbContext = Fastasys.Modules.HeroForce.Persistence.HeroDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Tests;

public sealed class HeroAvailabilityOwnershipPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveCategoriesAndReviewedAvailability()
    {
        const string previousOwnership = "20261228174647_TransferLodgingOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identities = await Identities();
        Assert.Equal(2, identities.Length);
        var categories = await db.HeroTaskCategories.OrderBy(row => row.Id).Select(row => row.Id).ToArrayAsync(ct);
        Assert.Equal(Enumerable.Range(1, 7), categories);
        var person = new Participant { FirstName = "Example" };
        var first = new DateOnly(2027, 3, 24);
        var original = new ParticipantHeroAvailability { Participant = person, Date = first, Period = HeroPeriod.Morning };
        var specific = new ParticipantHeroAvailability { Participant = person, Date = first, Period = HeroPeriod.Afternoon, CategoryId = 2 };
        var unreviewed = new ParticipantHeroAvailability { Participant = person, Date = first.AddDays(1), Period = HeroPeriod.Evening };
        db.AddRange(original, specific, unreviewed);
        await db.SaveChangesAsync(ct);
        await using var hero = new HeroDbContext(database.HeroOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => hero.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await hero.Database.MigrateAsync(ct);
        Assert.False(hero.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());
        Assert.Equal(categories, await hero.HeroTaskCategories.OrderBy(row => row.Id).Select(row => row.Id).ToArrayAsync(ct));

        var reviewed = new HeroAvailabilityKey(first, HeroPeriod.Morning);
        var replacement = new HeroAvailabilityKey(first.AddDays(2), HeroPeriod.Afternoon);
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await ParticipantModuleTestServices.Resolve<IHeroSignupWrites>(db).WriteReviewedAvailabilityAsync(person.Id,
                [reviewed], [replacement], transaction.GetDbTransaction(), ct);
            await transaction.RollbackAsync(ct);
        }
        Assert.Equal(original.Id, await hero.ParticipantHeroAvailability.Where(row => row.Date == first && row.CategoryId == null).Select(row => row.Id).SingleAsync(ct));
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await ParticipantModuleTestServices.Resolve<IHeroSignupWrites>(db).WriteReviewedAvailabilityAsync(person.Id,
                [reviewed], [replacement], transaction.GetDbTransaction(), ct);
            await transaction.CommitAsync(ct);
        }
        var rows = await hero.ParticipantHeroAvailability.AsNoTracking().ToArrayAsync(ct);
        Assert.Equal(3, rows.Length);
        Assert.Contains(rows, row => row.Id == specific.Id);
        Assert.Contains(rows, row => row.Id == unreviewed.Id);
        Assert.Contains(rows, row => row.Date == replacement.Date && row.Period == replacement.Period);
        Assert.DoesNotContain(rows, row => row.Id == original.Id);
        await hero.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(3, await hero.ParticipantHeroAvailability.CountAsync(ct));

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('hero_force_categories','participant_hero_availability') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
