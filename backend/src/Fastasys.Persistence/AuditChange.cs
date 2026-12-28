using System.Globalization;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.Persistence;

public sealed record AuditChange(string Type, EntityEntry Entry, string Action, string OriginalKey, string[]? ChangedFields)
{
    public AuditEntry ToAudit(int actor, DateTime now) =>
        new()
        {
            OccurredAtUtc = now,
            ActorUserId = actor,
            TargetType = Type,
            TargetId = Action == "create" ? Key(Entry) : OriginalKey,
            Action = Action,
            ChangedFields = ChangedFields,
        };

    public static string Key(EntityEntry entry) =>
        string.Join(
            "/",
            entry
                .Metadata.FindPrimaryKey()!
                .Properties.Select(key =>
                    entry.Property(key.Name).CurrentValue switch
                    {
                        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        var value => Convert.ToString(value, CultureInfo.InvariantCulture),
                    }
                )
        );

    public static string[]? ModifiedFields(EntityEntry entry, (string Property, string Label)[] allowed)
    {
        if (entry.State != EntityState.Modified) return null;
        var labels = allowed.Where(item =>
        {
            var property = entry.Property(item.Property);
            return property.IsModified && !Equals(property.OriginalValue, property.CurrentValue);
        }).Select(item => item.Label).Distinct().ToArray();
        return labels.Length == 0 ? null : labels;
    }
}
