using System.Data.Common;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.Modules.Food.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Food.Orders;

internal sealed record ReviewedFoodChanges(FoodOrderKey[] Removed, FoodOrderKey[] Added)
{
    internal static ReviewedFoodChanges Plan(IEnumerable<(FoodOrderKey Key, bool Active)> current, IReadOnlyCollection<FoodOrderKey> wanted)
    {
        var rows = current.ToArray();
        var previous = rows.Select(row => row.Key).ToHashSet();
        var requested = wanted.ToHashSet();
        return new(rows.Where(row => row.Active && !requested.Contains(row.Key)).Select(row => row.Key).ToArray(),
            requested.Where(key => !previous.Contains(key)).OrderBy(key => key.Date).ToArray());
    }
}

internal sealed class FoodSignupWrites : IFoodSignupWrites
{
    public async Task<IReadOnlyCollection<FoodOrderKey>?> LockForReviewAsync(int? participantId, int[] typeIds, int[] servingIds,
        DbTransaction transaction, CancellationToken ct)
    {
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<FoodDbContext>(transaction, options => new(options), ct);
        var existing = participantId is { } id ? await ReadKeysAsync(shared, id, ct) : [];
        var allTypes = typeIds.Concat(existing.Select(key => key.FoodTypeId)).Distinct().Order().ToArray();
        // Catalog edits acquire type then serving; staff serving orders/handouts hold the serving lock.
        // Acquire both before the participant FOR UPDATE so FK inserts never form an inverse lock cycle.
        if (allTypes.Length > 0)
        {
            var lockedTypes = await shared.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "FoodTypes" WHERE "Id" = ANY({allTypes}) ORDER BY "Id" FOR NO KEY UPDATE""").ToListAsync(ct);
            if (lockedTypes.Count != allTypes.Length) return null;
        }
        if (existing.Length > 0)
        {
            var dates = existing.Select(key => DateOnly.FromDateTime(key.Date)).Distinct().ToArray();
            var ownTypes = existing.Select(key => key.FoodTypeId).Distinct().ToArray();
            var ownServings = await shared.FoodServings.AsNoTracking().Where(serving => dates.Contains(serving.Date)
                && serving.FoodTypes.Any(type => ownTypes.Contains(type.Id))).Select(serving => serving.Id).ToArrayAsync(ct);
            servingIds = servingIds.Concat(ownServings).Distinct().Order().ToArray();
        }
        if (servingIds.Length > 0)
        {
            var lockedServings = await shared.Database.SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "FoodServings" WHERE "Id" = ANY({servingIds}) ORDER BY "Id" FOR UPDATE""").ToListAsync(ct);
            if (lockedServings.Count != servingIds.Length) return null;
        }
        return existing;
    }

    public async Task<bool> ReviewOrdersStillLockedAsync(int participantId, IReadOnlyCollection<FoodOrderKey> locked,
        DbTransaction transaction, CancellationToken ct)
    {
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<FoodDbContext>(transaction, options => new(options), ct);
        // The workflow now owns the participant row. Historical orders without a serving need
        // quantity-row locks too, but never wait here: a staff writer may hold an order and wait
        // for the participant FK. Refuse when even one expected row could not be locked.
        var lockedRows = await shared.Database.SqlQuery<int>($"""SELECT 1 AS "Value" FROM "ParticipantFoods" WHERE "ParticipantId" = {participantId} ORDER BY "FoodTypeId", "Date" FOR UPDATE SKIP LOCKED""").ToListAsync(ct);
        if (lockedRows.Count != locked.Count) return false;
        // An insert into a different serving can finish before the participant row is locked.
        // Refuse rather than reassess with a catalogue row that was not locked.
        return locked.ToHashSet().SetEquals(await ReadKeysAsync(shared, participantId, ct));
    }

    private static Task<FoodOrderKey[]> ReadKeysAsync(FoodDbContext db, int participantId, CancellationToken ct) =>
        db.ParticipantFoods.AsNoTracking().Where(order => order.ParticipantId == participantId)
            .Select(order => new FoodOrderKey(order.FoodTypeId, order.Date)).ToArrayAsync(ct);

    public async Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<FoodOrderKey> reviewed,
        IReadOnlyCollection<FoodOrderKey> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null)
            throw new InvalidOperationException("Reviewed food writes require the shared signup transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<FoodDbContext>(transaction, options => new(options), ct);
        var previous = reviewed.ToHashSet();
        var typeIds = previous.Concat(wanted).Select(key => key.FoodTypeId).Distinct().Order().ToArray();
        if (typeIds.Length > 0)
            await shared.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM "FoodTypes" WHERE "Id" = ANY({typeIds}) ORDER BY "Id" FOR NO KEY UPDATE""", ct);
        var all = await shared.ParticipantFoods.Include(o => o.FoodType).Where(o => o.ParticipantId == participantId).ToListAsync(ct);
        var current = all.Where(o => previous.Contains(new(o.FoodTypeId, o.Date))).ToList();
        if (current.Count != previous.Count) throw new DbUpdateConcurrencyException("Reviewed food rows changed before confirmation.");
        var retained = FoodSignupRetention.Retained(all.Select(o => new FoodSignupOrderFact(
            new FoodOrder(o.Date, o.FoodTypeId, o.FoodType.Price, o.FoodType.MealPeriod, o.Quantity), o.FoodType.Name, o.FoodType.NameEnglish,
            o.FoodType.IsActive && o.FoodType.IsOfferedInSignup)));
        var retainedKeys = retained.Select(o => new FoodOrderKey(o.Order.FoodTypeId, o.Order.Date)).ToHashSet();
        if (retainedKeys.Any(key => !previous.Contains(key)) || current.Any(o => o.FoodType.IsActive &&
            retainedKeys.Contains(new(o.FoodTypeId, o.Date)) && !wanted.Contains(new(o.FoodTypeId, o.Date))))
            throw new DbUpdateConcurrencyException("A staff food allocation changed before confirmation.");
        var plan = ReviewedFoodChanges.Plan(current.Select(o => (new FoodOrderKey(o.FoodTypeId, o.Date),
            o.FoodType.IsActive && o.FoodType.IsOfferedInSignup && !retainedKeys.Contains(new(o.FoodTypeId, o.Date)))), wanted);
        var addedIds = plan.Added.Select(key => key.FoodTypeId).Distinct().ToArray();
        if (addedIds.Length > 0)
        {
            var allowed = await shared.FoodTypes.AsNoTracking().Where(type => addedIds.Contains(type.Id) && type.IsActive && type.IsOfferedInSignup)
                .ToDictionaryAsync(type => type.Id, type => type.MealPeriod, ct);
            if (plan.Added.Any(key => !allowed.TryGetValue(key.FoodTypeId, out var period) || retained.Any(row =>
                period.HasValue && row.Order.MealPeriod == period && row.Order.Date.Date == key.Date.Date)))
                throw new DbUpdateConcurrencyException("Food is no longer available for self-service.");
        }
        shared.ParticipantFoods.RemoveRange(current.Where(o => plan.Removed.Contains(new FoodOrderKey(o.FoodTypeId, o.Date))));
        shared.ParticipantFoods.AddRange(plan.Added.Select(key => new ParticipantFood { ParticipantId = participantId, FoodTypeId = key.FoodTypeId, Date = key.Date, Quantity = 1 }));
        await shared.SaveChangesAsync(ct);
    }
}
