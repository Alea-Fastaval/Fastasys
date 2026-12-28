using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Persistence;

public interface IRoomLodgingWriteScope
{
    Task<IDbContextTransaction?> BeginAsync(CancellationToken ct);
}
