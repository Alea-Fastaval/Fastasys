using Fastasys.ApiService.Modules;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Lodging.Assignments;
using Fastasys.ApiService.Modules.Lodging.Planning;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class LodgingRoomCoordinationPostgresTests
{
    [PostgresFact]
    public async Task CapacityReductionAndNewAssignmentCannotBothCommitAgainstTheSameReview()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        var night = new DateOnly(2027, 3, 24);
        var convention = Options.Create(new ConventionOptions { Start = night, End = night.AddDays(1) });
        var room = new Room { Name = "Hall", Location = "School", Capacity = 20, AllowsSleeping = true, SleepingCapacity = 2, LodgingRoomType = "regular" };
        var first = new Participant { FirstName = "First", BirthDate = new DateOnly(1990, 1, 1), SleepingAreas = [SleepingArea.Regular] };
        var second = new Participant { FirstName = "Second", BirthDate = new DateOnly(1990, 1, 1), SleepingAreas = [SleepingArea.Regular] };
        await using (var setup = new FastasysDbContext(database.Options))
        {
            var ticket = new TicketType { Kind = TicketKind.Sleeping, Day = night, Name = "Wednesday night" };
            setup.AddRange(room, first, second, ticket);
            setup.ParticipantTickets.AddRange(
                new ParticipantTicket { Participant = first, TicketType = ticket },
                new ParticipantTicket { Participant = second, TicketType = ticket });
            await setup.SaveChangesAsync(ct);
            setup.LodgingAssignments.Add(new LodgingAssignment { ParticipantId = first.Id, RoomId = room.Id, Date = night });
            await setup.SaveChangesAsync(ct);
        }

        await using var roomDb = new FastasysDbContext(database.Options);
        await using var lodgingDb = new FastasysDbContext(database.Options);
        await using var ownedRoom = new Fastasys.Modules.Rooms.Persistence.RoomsDbContext(database.RoomsOptions);
        using var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddSingleton(roomDb).AddSingleton(ownedRoom).AddSingleton(convention)
            .AddFastasysModules().BuildServiceProvider();
        var save = services.GetRequiredService<SaveRoom>();
        var assign = ParticipantModuleTestServices.Resolve<SaveLodgingAssignments>(lodgingDb, convention);
        var preview = await save.ReadImpactAsync(room.Id, 0, ct);
        Assert.Equal(1, Assert.Single(preview.Conflicts!).Assigned);
        var reduction = save.ExecuteAsync(room.Id, new RoomFieldsDto("Hall", "School", 20, "",
            AllowsSleeping: true, SleepingCapacity: 0, LodgingImpactToken: preview.ImpactToken), ct);
        var placement = assign.ExecuteAsync([new(second.Id, night, room.Id, "assigned")], ct);
        await Task.WhenAll(reduction, placement);

        await using var verify = new FastasysDbContext(database.Options);
        var storedRoom = await verify.Rooms.SingleAsync(row => row.Id == room.Id, ct);
        var rows = await verify.LodgingAssignments.AsNoTracking().Where(row => row.RoomId == room.Id).ToArrayAsync(ct);
        Assert.Contains(rows, row => row.ParticipantId == first.Id);
        if (reduction.Result.Status == SaveRoomStatus.Saved)
        {
            Assert.Equal(LodgingWriteStatus.Invalid, placement.Result.Status);
            Assert.Equal("room_not_available", placement.Result.Code);
            Assert.Equal(0, storedRoom.SleepingCapacity);
            Assert.Single(rows);
        }
        else
        {
            Assert.Equal(SaveRoomStatus.CapacityConfirmationRequired, reduction.Result.Status);
            Assert.Equal(2, Assert.Single(reduction.Result.Conflicts!).Assigned);
            Assert.Equal(LodgingWriteStatus.Saved, placement.Result.Status);
            Assert.Equal(2, storedRoom.SleepingCapacity);
            Assert.Equal(2, rows.Length);
        }
    }
}
