using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class RoomFactsTests
{
    [Fact]
    public async Task BookableChoicesAndEffectiveLodgingCapacityHaveDifferentRoomPolicies()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var hall = new Room { Name = "Hall", IsBookable = false, AllowsSleeping = true, SleepingCapacity = 10, Capacity = 50 };
        var activityRoom = new Room { Name = "Activity", IsBookable = true, AllowsSleeping = false, SleepingCapacity = 4, Capacity = 20 };
        var uncatalogued = new Room { Name = "Unknown capacity", AllowsSleeping = true, SleepingCapacity = null };
        db.AddRange(hall, activityRoom, uncatalogued);
        await db.SaveChangesAsync(ct);

        var booking = TestRoomFacts.Booking(db);
        var lodging = TestRoomFacts.Lodging(db);
        Assert.Null(await booking.ReadBookabilityAsync(int.MaxValue, ct));
        Assert.False(await booking.ReadBookabilityAsync(hall.Id, ct));
        Assert.Contains(await booking.ReadBookableRoomsAsync(ct), room => room.Id == activityRoom.Id);
        Assert.DoesNotContain(await booking.ReadBookableRoomsAsync(ct), room => room.Id == hall.Id);

        var planner = await lodging.ReadPlanningRoomsAsync([activityRoom.Id], ct);
        Assert.Equal(10, Assert.Single(planner, room => room.Id == hall.Id).Capacity);
        Assert.Equal(0, Assert.Single(planner, room => room.Id == activityRoom.Id).Capacity);
        Assert.Equal(0, Assert.Single(planner, room => room.Id == uncatalogued.Id).Capacity);
        var limits = await lodging.ReadCapacitiesAsync([hall.Id, activityRoom.Id], ct);
        Assert.Equal(10, limits[hall.Id]);
        Assert.Equal(0, limits[activityRoom.Id]);
    }
}
