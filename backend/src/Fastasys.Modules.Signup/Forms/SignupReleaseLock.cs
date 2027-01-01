using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.Forms;

/// <summary>One transaction-scoped lock for the calendar and public release, including first-time row creation.</summary>
public static class SignupReleaseLock
{
    // Existing FastaSys advisory lock namespace: 1 programme, 2 users, 3 Junior capacity, 4 signup release.
    public static Task SharedAsync(DbContext db, CancellationToken ct) => AcquireAsync(db, false, ct);

    internal static Task ExclusiveAsync(DbContext db, CancellationToken ct) => AcquireAsync(db, true, ct);

    private static Task AcquireAsync(DbContext db, bool exclusive, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return Task.CompletedTask;
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Signup release locks require a transaction.");
        return exclusive
            ? db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({1179866192}, {4})", ct)
            : db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock_shared({1179866192}, {4})", ct);
    }
}
