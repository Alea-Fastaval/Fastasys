using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Services;

internal static class FoodOrders
{
    private static readonly TimeZoneInfo Copenhagen = TimeZoneInfo.FindSystemTimeZoneById("Europe/Copenhagen");

    public static DateTime LocalNow() => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Copenhagen);

    public static DateTime OrderDate(DateOnly date) => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

    public static Task<FoodServing?> GetServing(FastasysDbContext db, int id, CancellationToken ct) =>
        db.FoodServings.AsNoTracking().Include(serving => serving.FoodTypes).SingleOrDefaultAsync(serving => serving.Id == id, ct);

    public static IQueryable<ParticipantFood> ForServing(FastasysDbContext db, FoodServing serving)
    {
        var date = OrderDate(serving.Date);
        var types = serving.FoodTypes.Select(food => food.Id).ToArray();
        return db.ParticipantFoods.Where(order => order.Date == date && types.Contains(order.FoodTypeId) && !order.Participant.IsAnnulled);
    }

    public static async Task<int> AllocatedQuantity(FastasysDbContext db, ParticipantFood order, CancellationToken ct)
    {
        var handedOut = await db.Entry(order).Collection(item => item.Handouts).Query().CountAsync(item => item.UndoneAt == null, ct);
        var offered = await db.Entry(order).Collection(item => item.Offers).Query().CountAsync(item => item.ClosedAt == null, ct);
        return handedOut + offered;
    }

    // Serializes changes to orders, handouts, and offers for a serving, including creation of a buyer's order.
    public static Task<IDbContextTransaction?> LockServing(FastasysDbContext db, int id, CancellationToken ct) =>
        LockServings(db, [id], ct);

    public static Task<IDbContextTransaction?> LockServings(FastasysDbContext db, int[] ids, CancellationToken ct) =>
        Lock(db, ServingLockQuery(ids), ct);

    // Serialize edits to a dish and legacy orders for that dish.
    public static Task<IDbContextTransaction?> LockTypes(FastasysDbContext db, int[] ids, CancellationToken ct) =>
        Lock(db, $"SELECT 1 FROM \"FoodTypes\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR NO KEY UPDATE", ct);

    public static Task<int> LockServingRows(FastasysDbContext db, int[] ids, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(ServingLockQuery(ids), ct);

    private static FormattableString ServingLockQuery(int[] ids) =>
        $"SELECT 1 FROM \"FoodServings\" WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE";

    private static async Task<IDbContextTransaction?> Lock(FastasysDbContext db, FormattableString query, CancellationToken ct)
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
