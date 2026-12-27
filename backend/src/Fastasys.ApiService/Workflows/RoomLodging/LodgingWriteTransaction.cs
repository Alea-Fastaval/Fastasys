using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Workflows.RoomLodging;

internal static class LodgingWriteTransaction
{
    // Serializes planner saves and capacity changes (also room-attribute edits through the same room write path)
    // across app instances. Use READ COMMITTED: the statements after acquiring the lock see the preceding commit.
    public static async Task<IDbContextTransaction?> Begin(FastasysDbContext db, CancellationToken ct)
    {
        if (!db.Database.IsRelational())
            return null;

        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (db.Database.IsNpgsql())
                await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(464732070325408425)", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
