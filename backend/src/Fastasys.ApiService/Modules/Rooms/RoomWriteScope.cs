using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Rooms.Catalog;
using Fastasys.ApiService.Workflows.RoomLodging;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Rooms;

internal sealed class RoomWriteScope(FastasysDbContext db) : IRoomWriteScope
{
    public Task<IDbContextTransaction?> BeginAsync(CancellationToken ct) => LodgingWriteTransaction.Begin(db, ct);
}
