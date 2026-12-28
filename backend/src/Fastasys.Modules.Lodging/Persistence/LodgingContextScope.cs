using Fastasys.ApiService.Data;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Modules.Lodging.Persistence;

internal sealed class LodgingContextScope(IAuditRequest? auditRequest = null)
{
    internal Task<LodgingDbContext> EnlistAsync(IDbContextTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Lodging writes require the shared PostgreSQL transaction.");
        return ModuleDbContexts.EnlistPostgresAsync<LodgingDbContext>(transaction.GetDbTransaction(), options => new(options, auditRequest), ct);
    }
}
