using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Rooms.Catalog;

public interface IRoomWriteScope
{
    Task<IDbContextTransaction?> BeginAsync(CancellationToken ct);
}
