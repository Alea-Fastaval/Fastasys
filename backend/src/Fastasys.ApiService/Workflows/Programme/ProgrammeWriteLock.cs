using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Workflows.Programme;

internal static class ProgrammeWriteLock
{
    // One transaction-scoped lock protects committed programme mutations in the single API/database.
    // Acquire before reading programme facts or taking room/participant rows. Activities may first hold their
    // own schedule row; the Hero Force writer never locks schedule rows. Read committed sees the previous writer after waiting.
    // PostgreSQL advisory locks are released with the transaction; no separate process/broker is required.
    private static FormattableString LockQuery => $"SELECT pg_advisory_xact_lock({1179866192}, {1})";

    public static Task LockAsync(FastasysDbContext db, CancellationToken ct = default) => db.Database.IsNpgsql()
        ? db.Database.ExecuteSqlInterpolatedAsync(LockQuery, ct)
        : Task.CompletedTask;

    public static Task<IDbContextTransaction?> AcquireAsync(FastasysDbContext db, CancellationToken ct = default) =>
        PostgresWriteLock.AcquireAsync(db, LockQuery, ct);
}
