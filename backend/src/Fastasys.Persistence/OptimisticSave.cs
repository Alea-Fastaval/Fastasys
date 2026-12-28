using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.Persistence;

public static class OptimisticSave
{
    public static async Task<bool> TrySaveOptimisticAsync(this DbContext db, CancellationToken ct, bool uniqueViolationIsConflict = false)
    {
        try
        {
            await db.SaveChangesAsync(ct);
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
