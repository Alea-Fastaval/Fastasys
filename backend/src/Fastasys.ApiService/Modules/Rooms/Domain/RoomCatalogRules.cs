namespace Fastasys.ApiService.Modules.Rooms.Domain;

internal static class RoomCatalogRules
{
    internal const int MaxCapacity = 9999;

    internal static int EffectiveSleepingCapacity(bool allowsSleeping, int? sleepingCapacity) =>
        allowsSleeping ? sleepingCapacity ?? 0 : 0;

    internal static bool TryReadFields(string? name, string? location, int? capacity, string? description,
        out (string Name, string Location, int Capacity, string Description) fields)
    {
        fields = (name?.Trim() ?? "", location?.Trim() ?? "", capacity ?? -1, description?.Trim() ?? "");
        return fields.Name.Length is > 0 and <= 160 &&
            fields.Location.Length is > 0 and <= 160 &&
            fields.Capacity is >= 0 and <= MaxCapacity &&
            fields.Description.Length <= 1200;
    }
}
