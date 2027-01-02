using System.Data.Common;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Activities.Wishes;

internal sealed record ReviewedWishChanges(ReviewedActivityWish[] Remove, ActivitySignupWish[] Change, ActivitySignupWish[] Add)
{
    internal static ReviewedWishChanges Plan(IEnumerable<ReviewedActivityWish> current, IReadOnlyCollection<ReviewedActivityWish> reviewed,
        IReadOnlySet<int> offered, IReadOnlyList<ActivitySignupWish> wanted)
    {
        var before = reviewed.ToHashSet();
        if (!before.IsSubsetOf(current.ToHashSet())) throw new DbUpdateConcurrencyException("Reviewed activity wishes changed before confirmation.");
        var requested = new Dictionary<ReviewedActivityWish, int>();
        foreach (var wish in wanted) requested.TryAdd(new(wish.ScheduleId, wish.Role), wish.Priority);
        return new(
            before.Where(key => offered.Contains(key.ScheduleId) && !requested.ContainsKey(key)).ToArray(),
            before.Where(key => offered.Contains(key.ScheduleId) && requested.ContainsKey(key)).Select(key => new ActivitySignupWish(key.ScheduleId, key.Role, requested[key])).ToArray(),
            requested.Where(entry => !before.Contains(entry.Key)).Select(entry => new ActivitySignupWish(entry.Key.ScheduleId, entry.Key.Role, entry.Value)).ToArray());
    }
}

// Both kinds of wish have the same replacement rules. Adapt the stable group identity to the shared planner,
// never to a physical member occurrence.
internal sealed record ReviewedGroupWishChanges(ReviewedJuniorGroupWish[] Remove, JuniorGroupWish[] Change, JuniorGroupWish[] Add)
{
    internal static ReviewedGroupWishChanges Plan(IEnumerable<ReviewedJuniorGroupWish> current,
        IReadOnlyCollection<ReviewedJuniorGroupWish> reviewed, IReadOnlySet<int> offered, IReadOnlyList<JuniorGroupWish> wanted)
    {
        var plan = ReviewedWishChanges.Plan(current.Select(ToActivity), reviewed.Select(ToActivity).ToArray(), offered,
            wanted.Select(wish => new ActivitySignupWish(wish.GroupId, wish.Role, wish.Priority)).ToArray());
        return new(plan.Remove.Select(wish => new ReviewedJuniorGroupWish(wish.ScheduleId, wish.Role)).ToArray(),
            plan.Change.Select(ToGroup).ToArray(), plan.Add.Select(ToGroup).ToArray());
    }

    private static ReviewedActivityWish ToActivity(ReviewedJuniorGroupWish wish) => new(wish.GroupId, wish.Role);
    private static JuniorGroupWish ToGroup(ActivitySignupWish wish) => new(wish.ScheduleId, wish.Role, wish.Priority);
}

internal sealed class ActivityWishWrites(ActivitiesDbContext db) : IActivityWishWrites
{
    public async Task ReplaceReviewedAsync(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed,
        IReadOnlySet<int> offeredScheduleIds, IReadOnlyList<ActivitySignupWish> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Signup wishes require the shared signup transaction.");
        await using var shared = await EnlistAsync(transaction, ct);
        var rows = await Current(shared, participantId, ct);
        var plan = ReviewedWishChanges.Plan(rows.Select(Key), reviewed, offeredScheduleIds, wanted);
        shared.ScheduleSignups.RemoveRange(rows.Where(row => plan.Remove.Contains(Key(row))));
        foreach (var change in plan.Change) rows.Single(row => Key(row) == Key(change)).Priority = change.Priority;
        foreach (var add in plan.Add) shared.ScheduleSignups.Add(New(participantId, add));
        await shared.SaveChangesAsync(ct);
    }

    public async Task ReplaceReviewedGroupsAsync(int participantId, IReadOnlyCollection<ReviewedJuniorGroupWish> reviewed,
        IReadOnlySet<int> offeredGroupIds, IReadOnlyList<JuniorGroupWish> wanted, DbTransaction? transaction, CancellationToken ct)
    {
        if (reviewed.Count == 0 && wanted.Count == 0) return;
        if (transaction is null) throw new InvalidOperationException("Signup wishes require the shared signup transaction.");
        await using var shared = await EnlistAsync(transaction, ct);
        var rows = await shared.JuniorSignupGroupWishes.Where(row => row.ParticipantId == participantId).ToListAsync(ct);
        var plan = ReviewedGroupWishChanges.Plan(rows.Select(GroupKey), reviewed, offeredGroupIds, wanted);
        var roleChangedGroups = plan.Remove.Select(wish => wish.GroupId).Concat(plan.Add.Select(wish => wish.GroupId)).Distinct().ToArray();
        // An allocated seat is an actual programme assignment, not a removable signup preference.
        if (roleChangedGroups.Length > 0 && await shared.RunSeats.AnyAsync(seat => seat.ParticipantId == participantId
            && seat.Run.Schedule.CancelledAt == null && shared.JuniorSignupGroupMembers.Any(member =>
                member.ScheduleId == seat.Run.ScheduleId && roleChangedGroups.Contains(member.GroupId)), ct))
            throw new DbUpdateConcurrencyException("A Junior group wish already has an allocated seat.");
        shared.JuniorSignupGroupWishes.RemoveRange(rows.Where(row => plan.Remove.Contains(GroupKey(row))));
        foreach (var change in plan.Change) rows.Single(row => GroupKey(row) == new ReviewedJuniorGroupWish(change.GroupId, change.Role)).Priority = change.Priority;
        foreach (var add in plan.Add) shared.JuniorSignupGroupWishes.Add(new JuniorSignupGroupWish
        {
            ParticipantId = participantId,
            GroupId = add.GroupId,
            Role = add.Role,
            Priority = add.Priority
        });
        await shared.SaveChangesAsync(ct);
    }

    public async Task ReplaceAsync(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed, IReadOnlyList<ActivitySignupWish> choices, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var shared = transaction is null ? null : await EnlistAsync(transaction, ct);
        var owner = shared ?? db;
        var rows = await Current(owner, participantId, ct);
        var plan = ReviewedWishChanges.Plan(rows.Select(Key), reviewed, reviewed.Select(key => key.ScheduleId).ToHashSet(), choices);
        owner.ScheduleSignups.RemoveRange(rows.Where(row => plan.Remove.Contains(Key(row))));
        foreach (var change in plan.Change) rows.Single(row => Key(row) == Key(change)).Priority = change.Priority;
        foreach (var add in plan.Add) owner.ScheduleSignups.Add(New(participantId, add));
        await owner.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(int participantId, ReviewedActivityWish source, ActivitySignupWish target, DbTransaction? transaction, CancellationToken ct = default)
    {
        await using var shared = transaction is null ? null : await EnlistAsync(transaction, ct);
        var owner = shared ?? db;
        var row = await owner.ScheduleSignups.SingleOrDefaultAsync(row => row.ParticipantId == participantId && row.ScheduleId == source.ScheduleId && row.Role == source.Role, ct)
            ?? throw new DbUpdateConcurrencyException("Wish no longer exists.");
        if (source != Key(target))
        {
            owner.ScheduleSignups.Remove(row);
            owner.ScheduleSignups.Add(New(participantId, target));
        }
        else row.Priority = target.Priority;
        await owner.SaveChangesAsync(ct);
    }

    public async Task UpdatePrioritiesAsync(int participantId, IReadOnlyList<ActivitySignupWish> choices, CancellationToken ct = default)
    {
        var rows = await Current(db, participantId, ct);
        foreach (var choice in choices) rows.Single(row => Key(row) == Key(choice)).Priority = choice.Priority;
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(int participantId, ReviewedActivityWish key, CancellationToken ct = default)
    {
        var row = await db.ScheduleSignups.SingleAsync(row => row.ParticipantId == participantId && row.ScheduleId == key.ScheduleId && row.Role == key.Role, ct);
        db.ScheduleSignups.Remove(row);
        await db.SaveChangesAsync(ct);
    }

    public async Task RemoveParticipantAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Participant wish removal requires the shared deletion transaction.");
        await using var shared = await EnlistAsync(transaction, ct);
        await shared.ScheduleSignups.Where(row => row.ParticipantId == participantId).ExecuteDeleteAsync(ct);
        await shared.JuniorSignupGroupWishes.Where(row => row.ParticipantId == participantId).ExecuteDeleteAsync(ct);
    }

    private static Task<ActivitiesDbContext> EnlistAsync(DbTransaction transaction, CancellationToken ct) =>
        ModuleDbContexts.EnlistPostgresAsync<ActivitiesDbContext>(transaction, options => new(options), ct);
    private static Task<List<ScheduleSignup>> Current(ActivitiesDbContext owner, int participantId, CancellationToken ct) =>
        owner.ScheduleSignups.Where(row => row.ParticipantId == participantId).ToListAsync(ct);
    private static ReviewedJuniorGroupWish GroupKey(JuniorSignupGroupWish row) => new(row.GroupId, row.Role);
    private static ReviewedActivityWish Key(ScheduleSignup row) => new(row.ScheduleId, row.Role);
    private static ReviewedActivityWish Key(ActivitySignupWish wish) => new(wish.ScheduleId, wish.Role);
    private static ScheduleSignup New(int participantId, ActivitySignupWish wish) =>
        new() { ParticipantId = participantId, ScheduleId = wish.ScheduleId, Role = wish.Role, Priority = wish.Priority };
}
