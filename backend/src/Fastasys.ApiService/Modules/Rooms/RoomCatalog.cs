using Fastasys.Modules.Rooms;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Modules.Rooms.Contracts;
using Fastasys.ApiService.Modules.Rooms.Domain;
using Fastasys.ApiService.ReadProjections.Rooms;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Rooms;

internal sealed class RoomCatalog(FastasysDbContext db) : IRoomBookingFacts, IRoomLodgingFacts
{
    public Task<bool?> ReadBookabilityAsync(int id, CancellationToken ct = default) =>
        db.Rooms.AsNoTracking().Where(room => room.Id == id)
            .Select(room => (bool?)room.IsBookable).SingleOrDefaultAsync(ct);

    public async Task<IReadOnlyList<BookableRoom>> ReadBookableRoomsAsync(CancellationToken ct = default) =>
        await db.Rooms.AsNoTracking().Where(room => room.IsBookable)
            .Select(room => new BookableRoom(room.Id, room.Name, room.Location)).ToListAsync(ct);

    public async Task<IReadOnlyList<LodgingRoomFact>> ReadPlanningRoomsAsync(int[] assignedRoomIds, CancellationToken ct) =>
        (await db.Rooms.AsNoTracking().Where(room => room.AllowsSleeping || assignedRoomIds.Contains(room.Id))
            .OrderBy(room => room.Name).ThenBy(room => room.Id)
            .Select(room => new
            {
                room.Id,
                room.Name,
                room.Location,
                room.AllowsSleeping,
                room.SleepingCapacity,
                room.LodgingRoomType,
                room.IsDefaultLodgingRoom
            })
            .ToArrayAsync(ct)).Select(room => new LodgingRoomFact(room.Id, room.Name, room.Location,
                RoomCatalogRules.EffectiveSleepingCapacity(room.AllowsSleeping, room.SleepingCapacity),
                room.LodgingRoomType, room.IsDefaultLodgingRoom)).ToArray();

    public async Task<IReadOnlyDictionary<int, int>> ReadCapacitiesAsync(int[] roomIds, CancellationToken ct) =>
        await db.Rooms.AsNoTracking().Where(room => roomIds.Contains(room.Id))
            .Select(room => new { room.Id, room.AllowsSleeping, room.SleepingCapacity })
            .ToDictionaryAsync(room => room.Id,
                room => RoomCatalogRules.EffectiveSleepingCapacity(room.AllowsSleeping, room.SleepingCapacity), ct);
}

public static class RoomsModule
{
    public static IServiceCollection AddRoomsModule(this IServiceCollection services) =>
        services.AddRoomsPersistence()
            .AddScoped<IRoomWriteScope, RoomWriteScope>()
            .AddScoped<IRoomBookingFacts, RoomCatalog>()
            .AddScoped<IRoomLodgingFacts, RoomCatalog>()
            .AddScoped<IRoomActivityProjection, RoomActivityProjection>()
            .AddScoped<IRoomLodgingImpact, RoomLodgingImpact>();
}
