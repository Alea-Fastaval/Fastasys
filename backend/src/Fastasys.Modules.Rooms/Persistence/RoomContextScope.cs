using Fastasys.ApiService.Data;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Modules.Rooms.Persistence;

internal sealed class RoomContextScope(RoomsDbContext db, IAuditRequest? auditRequest = null)
{
    internal async Task<RoomsDbContext> EnlistAsync(IDbContextTransaction? transaction, CancellationToken ct) =>
        transaction is null ? db : await ModuleDbContexts.EnlistPostgresAsync<RoomsDbContext>(transaction.GetDbTransaction(), options => new(options, auditRequest), ct);
}
