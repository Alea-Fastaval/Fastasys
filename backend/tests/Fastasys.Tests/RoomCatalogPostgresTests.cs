using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class RoomCatalogPostgresTests
{
    [PostgresFact]
    public async Task CapacityPreviewAndSavePreserveRoomAndAssignmentsWhenConfirmationIsMissing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        var night = new DateOnly(2027, 3, 24);
        var convention = Options.Create(new ConventionOptions { Start = night, End = night.AddDays(1) });
        var room = new Room { Name = "Hall", Location = "School", Capacity = 20, AllowsSleeping = true, SleepingCapacity = 1 };
        var participant = new Participant { FirstName = "Synthetic" };
        await using (var setup = new FastasysDbContext(database.Options))
        {
            setup.AddRange(room, participant);
            await setup.SaveChangesAsync(ct);
            setup.LodgingAssignments.Add(new LodgingAssignment { ParticipantId = participant.Id, RoomId = room.Id, Date = night });
            await setup.SaveChangesAsync(ct);
        }

        await using var db = new FastasysDbContext(database.Options);
        await using var roomContext = new Fastasys.Modules.Rooms.Persistence.RoomsDbContext(database.RoomsOptions);
        using var services = new ServiceCollection().AddSingleton(db).AddSingleton(roomContext).AddSingleton(convention)
            .AddFastasysModules().BuildServiceProvider();
        var save = services.GetRequiredService<SaveRoom>();
        var draft = new RoomFieldsDto("Changed", "School", 21, "New description", AllowsSleeping: false);
        var preview = await save.ReadImpactAsync(room.Id, 0, ct);
        Assert.Equal(SaveRoomStatus.Saved, preview.Status);
        Assert.Single(preview.Conflicts!);
        var rejected = await save.ExecuteAsync(room.Id, draft, ct);
        Assert.Equal(SaveRoomStatus.CapacityConfirmationRequired, rejected.Status);
        Assert.Equal(preview.ImpactToken, rejected.ImpactToken);

        await using (var verify = new FastasysDbContext(database.Options))
        {
            var stored = await verify.Rooms.SingleAsync(item => item.Id == room.Id, ct);
            Assert.Equal("Hall", stored.Name);
            Assert.Equal(20, stored.Capacity);
            Assert.True(stored.AllowsSleeping);
            Assert.Equal(1, stored.SleepingCapacity);
            Assert.Equal(room.Id, (await verify.LodgingAssignments.SingleAsync(ct)).RoomId);
        }

        var saved = await save.ExecuteAsync(room.Id, draft with { LodgingImpactToken = preview.ImpactToken }, ct);
        Assert.Equal(SaveRoomStatus.Saved, saved.Status);
        await using var after = new FastasysDbContext(database.Options);
        var updated = await after.Rooms.SingleAsync(item => item.Id == room.Id, ct);
        Assert.Equal("Changed", updated.Name);
        Assert.Equal(21, updated.Capacity);
        Assert.False(updated.AllowsSleeping);
        Assert.Equal(room.Id, (await after.LodgingAssignments.SingleAsync(ct)).RoomId);
    }
}
