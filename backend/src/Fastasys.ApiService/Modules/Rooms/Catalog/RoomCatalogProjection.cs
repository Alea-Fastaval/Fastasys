using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Modules.Rooms.Catalog;

internal static class RoomCatalogProjection
{
    internal static IQueryable<RoomAttachment> Photos(FastasysDbContext db) =>
        db.RoomAttachments.Where(item => item.ContentType == "image/png" || item.ContentType == "image/jpeg");

    internal static RoomDto ToDto(Room room, int photoCount) =>
        new(room.Id, room.Name, room.Location, room.Capacity, room.Description)
        {
            IsBookable = room.IsBookable,
            PhotoCount = photoCount,
            AllowsSleeping = room.AllowsSleeping,
            SleepingCapacity = room.SleepingCapacity,
            LodgingRoomType = room.LodgingRoomType,
            IsDefaultLodgingRoom = room.IsDefaultLodgingRoom,
            Attributes = room.Attributes.OrderBy(value => value.DefinitionId).Select(value => new RoomAttributeAssignmentDto(
                value.DefinitionId,
                JsonSerializer.SerializeToElement(value.BooleanValue is bool flag ? (object)flag
                    : value.IntegerValue is int number ? number : value.TextValue))).ToArray(),
        };
}
