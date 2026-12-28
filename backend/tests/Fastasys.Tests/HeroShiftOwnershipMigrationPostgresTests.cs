using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using HeroDbContext = Fastasys.Modules.HeroForce.Persistence.HeroDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class HeroShiftOwnershipMigrationPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveShiftStaffingRequestAndAssignment()
    {
        const string previousOwnership = "20261228180445_TransferHeroAvailabilityOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identities = await Identities();
        Assert.Equal(4, identities.Length);
        var start = new DateTime(2027, 3, 24, 10, 0, 0, DateTimeKind.Utc);
        var category = new HeroForceCategory { Name = "Legacy", AvailabilityCategoryId = 2 };
        var request = new HeroStaffingRequest { OrganizerAreaId = 1, Title = "Original staffing", Description = "Original", MeetingPlace = "Hall", RequestedParticipants = 3, StartTime = start, EndTime = start.AddHours(2), Revision = 2 };
        var shift = new HeroForceShift { Category = category, StaffingRequest = request, Title = "Legacy shift", StartTime = start, EndTime = start.AddHours(2), MaxParticipants = 2, MeetingPlace = "Hall" };
        shift.Participants.Add(new HeroForceShiftParticipant { ParticipantId = 1001, SignedUpAt = start.AddDays(-1) });
        db.HeroForceShifts.Add(shift);
        await db.SaveChangesAsync(ct);
        await using var hero = new HeroDbContext(database.HeroOptions);
        await hero.GetService<IMigrator>().MigrateAsync("20261228180447_AdoptExistingHeroAvailability", ct);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => hero.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await hero.Database.MigrateAsync(ct);
        Assert.False(hero.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());
        Assert.Equal(category.AvailabilityCategoryId, await hero.HeroForceCategories.Select(row => row.AvailabilityCategoryId).SingleAsync(ct));
        Assert.Equal(request.Revision, await hero.HeroStaffingRequests.Select(row => row.Revision).SingleAsync(ct));
        Assert.Equal(request.Id, await hero.HeroForceShifts.Select(row => row.StaffingRequestId).SingleAsync(ct));
        Assert.Equal(1001, await hero.HeroForceShiftParticipants.Select(row => row.ParticipantId).SingleAsync(ct));
        // Roll back only the shifts adoption marker, preserving the already-adopted availability package.
        await hero.GetService<IMigrator>().MigrateAsync("20261228180447_AdoptExistingHeroAvailability", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(shift.Id, await hero.HeroForceShiftParticipants.Select(row => row.ShiftId).SingleAsync(ct));

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('HeroForceCategories','HeroForceShifts','HeroForceShiftParticipants','HeroStaffingRequests') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
