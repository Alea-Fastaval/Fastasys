using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Modules.Activities.Schedules;

/// <summary>Serializes cancellation and new preferences/runs/seats for the same scheduled occurrence.</summary>
public static class ScheduleWriteLock
{
    // Room allocation and restoration use the same ordered locks before checking active bookings.
    public static Task AcquireRoomsAsync(FastasysDbContext db) => db.Database.IsNpgsql()
        ? db.Database.ExecuteSqlRawAsync("SELECT \"Id\" FROM \"Rooms\" ORDER BY \"Id\" FOR UPDATE")
        : Task.CompletedTask;

    public static async Task<IDbContextTransaction?> AcquireAsync(FastasysDbContext db, int scheduleId)
    {
        // Unit tests use EF's in-memory provider; deployed data uses PostgreSQL.
        if (!db.Database.IsNpgsql()) return null;
        var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM schedule WHERE \"Id\" = {scheduleId} FOR UPDATE");
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    // The same lock inside a transaction the caller has begun (the signup's confirm)
    public static async Task LockAsync(FastasysDbContext db, IEnumerable<int> scheduleIds, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return;
        var ids = scheduleIds.Distinct().Order().ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM schedule WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE",
            ct
        );
    }

    // The participant editors save several schedules at once. The rows are locked in id order, so two requests
    // can't deadlock.
    public static async Task<IDbContextTransaction?> AcquireAsync(FastasysDbContext db, IEnumerable<int> scheduleIds)
    {
        if (!db.Database.IsNpgsql()) return null;
        var ids = scheduleIds.Distinct().Order().ToArray();
        var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM schedule WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE"
            );
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
