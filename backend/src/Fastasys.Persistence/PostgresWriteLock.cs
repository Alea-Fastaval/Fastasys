using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Persistence;

public static class PostgresWriteLock
{
    // The calling slice chooses its parameterized lock SQL and owns the returned transaction.
    public static async Task<IDbContextTransaction?> AcquireAsync(
        DbContext db, FormattableString query, CancellationToken ct = default)
    {
        if (!db.Database.IsNpgsql()) return null;

        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(query, ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
