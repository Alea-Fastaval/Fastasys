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

        return await Fastasys.Persistence.AuditedSave.ExecuteAsync(this, base.SaveChangesAsync, acceptAllChangesOnSuccess, actor, changes, cancellationToken);
    }
}
