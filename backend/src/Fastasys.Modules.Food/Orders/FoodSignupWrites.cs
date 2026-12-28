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
    public async Task WriteReviewedOrdersAsync(int participantId, IReadOnlyCollection<FoodOrderKey> reviewed,
        IReadOnlyCollection<FoodOrderKey> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null)
            throw new InvalidOperationException("Reviewed food writes require the shared signup transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<FoodDbContext>(transaction, options => new(options), ct);
        var previous = reviewed.ToHashSet();
        var all = await shared.ParticipantFoods.Include(o => o.FoodType).Where(o => o.ParticipantId == participantId).ToListAsync(ct);
        var current = all.Where(o => previous.Contains(new(o.FoodTypeId, o.Date))).ToList();
        if (current.Count != previous.Count) throw new DbUpdateConcurrencyException("Reviewed food rows changed before confirmation.");
        var plan = ReviewedFoodChanges.Plan(current.Select(o => (new FoodOrderKey(o.FoodTypeId, o.Date), o.FoodType.IsActive)), wanted);
        shared.ParticipantFoods.RemoveRange(current.Where(o => plan.Removed.Contains(new FoodOrderKey(o.FoodTypeId, o.Date))));
        shared.ParticipantFoods.AddRange(plan.Added.Select(key => new ParticipantFood { ParticipantId = participantId, FoodTypeId = key.FoodTypeId, Date = key.Date, Quantity = 1 }));
        await shared.SaveChangesAsync(ct);
    }
}
