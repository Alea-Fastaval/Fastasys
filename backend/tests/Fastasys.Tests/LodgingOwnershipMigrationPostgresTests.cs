using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using LodgingDbContext = Fastasys.Modules.Lodging.Persistence.LodgingDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class LodgingOwnershipMigrationPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveAssignmentsAndGroups()
    {
        const string previousOwnership = "20261228173336_TransferRoomsOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identities = await Identities();
        Assert.Equal(3, identities.Length);
        var night = new DateOnly(2027, 3, 24);
        var room = new Room { Name = "Hall", AllowsSleeping = true, SleepingCapacity = 5, LodgingRoomType = "regular" };
        var first = new Participant { FirstName = "Example" };
        var second = new Participant { FirstName = "Other" };
        db.AddRange(room, first, second);
        await db.SaveChangesAsync(ct);
        var group = new LodgingGroup { EditionStart = night };
        db.LodgingGroupMembers.AddRange(new LodgingGroupMember { ParticipantId = first.Id, EditionStart = night, Group = group },
            new LodgingGroupMember { ParticipantId = second.Id, EditionStart = night, Group = group });
        db.LodgingAssignments.AddRange(new LodgingAssignment { ParticipantId = first.Id, Date = night, RoomId = room.Id },
            new LodgingAssignment { ParticipantId = second.Id, Date = night });
        await db.SaveChangesAsync(ct);
        await using var lodging = new LodgingDbContext(database.LodgingOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => lodging.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await lodging.Database.MigrateAsync(ct);
        Assert.False(lodging.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());
        Assert.Equal(room.Id, await lodging.LodgingAssignments.Where(row => row.ParticipantId == first.Id).Select(row => row.RoomId).SingleAsync(ct));
        Assert.Null(await lodging.LodgingAssignments.Where(row => row.ParticipantId == second.Id).Select(row => row.RoomId).SingleAsync(ct));
        Assert.Equal(2, await lodging.LodgingGroupMembers.CountAsync(row => row.GroupId == group.Id, ct));
        await lodging.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.Equal(2, await lodging.LodgingAssignments.CountAsync(ct));
        Assert.Equal(group.Id, await lodging.LodgingGroups.Select(row => row.Id).SingleAsync(ct));

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('lodging_assignments','lodging_groups','lodging_group_members') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
