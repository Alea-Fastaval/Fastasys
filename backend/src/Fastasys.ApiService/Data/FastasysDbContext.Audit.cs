using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Data;

public partial class FastasysDbContext
{
    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default
    )
    {
        if (
            CommittedAudit.Actor(request?.HttpContext) is not int actor
            || CommittedAudit.Capture(ChangeTracker) is not { Length: > 0 } changes
        )
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);

        // These audited write paths use the normal accepting SaveChanges overload. We need EF-generated
        // identifiers after the first save, so both saves must be inside one DB transaction.
        if (!acceptAllChangesOnSuccess)
            throw new NotSupportedException("Audited saves require accepting tracked changes.");

        var outer = Database.CurrentTransaction;
        await using var owned =
            Database.IsRelational() && outer is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        var savepoint = $"audit_{Guid.NewGuid():N}";
        if (outer is not null)
            await outer.CreateSavepointAsync(savepoint, cancellationToken);

        var changesSaved = false;
        AuditEntry[] audit = [];
        try
        {
            var affected = await base.SaveChangesAsync(true, cancellationToken);
            changesSaved = true;
            var now = DateTime.UtcNow;
            audit = changes.Select(change => change.ToAudit(actor, now)).ToArray();
            AuditEntries.AddRange(audit);
            await base.SaveChangesAsync(true, cancellationToken);
            if (owned is not null)
                await owned.CommitAsync(cancellationToken);
            else if (outer is not null)
                await outer.ReleaseSavepointAsync(savepoint, cancellationToken);
            return affected;
        }
        catch (Exception exception)
        {
            if (outer is not null)
                await outer.RollbackToSavepointAsync(savepoint, CancellationToken.None);
            // After a successful first save EF has accepted the state. Do not retry those
            // now-rolled-back changes as though this were a retryable domain SaveChanges error.
            if (changesSaved)
            {
                foreach (var item in audit)
                    Entry(item).State = EntityState.Detached;
                throw new InvalidOperationException("The audited database change could not be committed.", exception);
            }
            throw;
        }
    }
}
