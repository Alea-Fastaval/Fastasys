using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Persistence;

public static class AuditedSave
{
    public static async Task<int> ExecuteAsync(DbContext db, Func<bool, CancellationToken, Task<int>> save, bool acceptAllChangesOnSuccess, int actor, AuditChange[] changes, CancellationToken cancellationToken)
    {
        // These audited write paths use the normal accepting SaveChanges overload. We need EF-generated
        // identifiers after the first save, so both saves must be inside one DB transaction.
        if (!acceptAllChangesOnSuccess)
            throw new NotSupportedException("Audited saves require accepting tracked changes.");

        var outer = db.Database.CurrentTransaction;
        await using var owned =
            db.Database.IsRelational() && outer is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        var savepoint = $"audit_{Guid.NewGuid():N}";
        if (outer is not null)
            await outer.CreateSavepointAsync(savepoint, cancellationToken);

        var changesSaved = false;
        AuditEntry[] audit = [];
        try
        {
            var affected = await save(true, cancellationToken);
            changesSaved = true;
            var now = DateTime.UtcNow;
            audit = changes.Select(change => change.ToAudit(actor, now)).ToArray();
            db.Set<AuditEntry>().AddRange(audit);
            await save(true, cancellationToken);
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
                    db.Entry(item).State = EntityState.Detached;
                throw new InvalidOperationException("The audited database change could not be committed.", exception);
            }
            throw;
        }
    }
}
