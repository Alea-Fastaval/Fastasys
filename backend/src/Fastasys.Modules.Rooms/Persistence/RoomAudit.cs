using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Fastasys.Modules.Rooms.Persistence;

internal static class RoomAudit
{
    internal static AuditChange[] Capture(ChangeTracker tracker)
    {
        var changes = new List<AuditChange>();
        foreach (var entry in tracker.Entries())
        {
            var action = entry.State switch
            {
                EntityState.Added => "create",
                EntityState.Modified => "update",
                EntityState.Deleted => "delete",
                _ => null,
            };
            var target = entry.Entity switch
            {
                Room => "room",
                RoomAttributeDefinition => "roomAttribute",
                RoomAttributeValue => "roomAttributeValue",
                RoomAttachment => "roomAttachment",
                VenueRoomMap => "venueRoomMap",
                _ => null,
            };
            if (action is null || target is null) continue;
            (string Property, string Label)[] allowed = entry.Entity switch
            {
                Room =>
                [
                    (nameof(Room.Name), "name"),
                    (nameof(Room.Location), "location"),
                    (nameof(Room.Capacity), "capacity"),
                    (nameof(Room.SleepingCapacity), "sleepingCapacity"),
                    (nameof(Room.AllowsSleeping), "allowsSleeping"),
                    (nameof(Room.IsBookable), "bookable"),
                    (nameof(Room.Description), "description"),
                ],
                RoomAttributeDefinition =>
                [
                    (nameof(RoomAttributeDefinition.Name), "name"),
                    (nameof(RoomAttributeDefinition.Type), "type"),
                    (nameof(RoomAttributeDefinition.OptionsJson), "options"),
                ],
                RoomAttributeValue =>
                [
                    (nameof(RoomAttributeValue.BooleanValue), "attributeValue"),
                    (nameof(RoomAttributeValue.IntegerValue), "attributeValue"),
                    (nameof(RoomAttributeValue.TextValue), "attributeValue"),
                ],
                _ => [],
            };
            changes.Add(new(target, entry, action, action == "create" ? "" : AuditChange.Key(entry), AuditChange.ModifiedFields(entry, allowed)));
        }
        return [.. changes];
    }
}
