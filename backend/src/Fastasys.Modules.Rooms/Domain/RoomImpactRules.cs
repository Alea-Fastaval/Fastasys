using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fastasys.ApiService.Modules.Rooms.Contracts;

namespace Fastasys.ApiService.Modules.Rooms.Domain;

internal static class RoomImpactRules
{
    // Not a credential: a confirmation is only valid for the occupancy and capacity the room editor saw.
    public static string ImpactToken(int roomId, int oldCapacity, int newCapacity, IReadOnlyList<RoomCapacityConflict> conflicts)
    {
        var summary = string.Join('|', conflicts.OrderBy(row => row.Date).Select(row =>
            FormattableString.Invariant($"{row.Date:yyyy-MM-dd}:{row.Assigned}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{roomId}|{oldCapacity}|{newCapacity}|{summary}"))));
    }

    internal static bool IsRoomType(string type) => type is "regular" or "sober" or "youth" or "organizer" or "family";
}
