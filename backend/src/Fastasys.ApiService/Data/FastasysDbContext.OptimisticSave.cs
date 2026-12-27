using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Data;

public partial class FastasysDbContext
{
    public async Task<bool> TrySaveOptimisticAsync(CancellationToken ct, bool uniqueViolationIsConflict = false)
    {
        try
        {
            await SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException error) when (uniqueViolationIsConflict
            && error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return false;
        }
    }
}
