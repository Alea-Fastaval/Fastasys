using Fastasys.ApiService.Modules.Rooms.Attributes;
using Fastasys.ApiService.Modules.Rooms.Attachments;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Modules.Rooms.Maps;
using Fastasys.Modules.Rooms.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Rooms;

public static class RoomsPersistenceModule
{
    public static IServiceCollection AddRoomsPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<RoomsDbContext>(RoomsDbContext.HistoryTable, "RoomsFallback")
            .AddScoped<RoomContextScope>()
            .AddScoped<SaveRoom, SaveRoomOperations>()
            .AddScoped<IRoomOperations, RoomOperations>()
            .AddScoped<IRoomAttributeOperations, RoomAttributeOperations>()
            .AddScoped<IRoomAttachments, RoomAttachmentOperations>()
            .AddScoped<IVenueRoomMaps, VenueRoomMapOperations>();

    public static async Task SeedDemoRoomsAsync(this IServiceProvider provider)
    {
        var db = provider.GetRequiredService<RoomsDbContext>();
        db.Rooms.AddRange(
            new Room { Name = "Lokale A1", Location = "Bygning A, 1. sal", Capacity = 10, Description = "Quiet RPG room with 1 table and 8 chairs." },
            new Room { Name = "Brætspilshallen", Location = "Hovedbygningen", Capacity = 100, Description = "Large open hall for board games." }
        );
        await db.SaveChangesAsync();
    }
}
