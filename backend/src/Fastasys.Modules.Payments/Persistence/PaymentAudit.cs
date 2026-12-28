using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Fastasys.Modules.Payments.Persistence;

internal static class PaymentAudit
{
    internal static AuditChange[] Capture(ChangeTracker tracker)
    {
        var changes = new List<AuditChange>();
        foreach (var entry in tracker.Entries())
        {
            if (entry.Entity is not Payment) continue;
            var action = entry.State switch
            {
                EntityState.Added => "create",
                EntityState.Modified => "update",
                EntityState.Deleted => "delete",
                _ => null,
            };
            if (action is not null)
                changes.Add(new("payment", entry, action, action == "create" ? "" : AuditChange.Key(entry), null));
        }
        return [.. changes];
    }
}
