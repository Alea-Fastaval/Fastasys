using Fastasys.ApiService.Data;
using Fastasys.Persistence;
using Fastasys.ApiService.Workflows.RoomLodging;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Workflows.RoomLodging;

internal sealed class RoomLodgingWriteScope(FastasysDbContext db) : IRoomLodgingWriteScope
{
    public Task<IDbContextTransaction?> BeginAsync(CancellationToken ct) => LodgingWriteTransaction.Begin(db, ct);
}
