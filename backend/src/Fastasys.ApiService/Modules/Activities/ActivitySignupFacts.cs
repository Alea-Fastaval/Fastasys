using Fastasys.ApiService.Modules.Activities.Schedules;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities;

internal sealed class ActivitySignupFacts(FastasysDbContext db) : IActivitySignupFacts
{
    public async Task<IReadOnlyList<ActivitySignupOffer>> ReadOffersAsync(CancellationToken ct) =>
        await db.Activities.AsNoTracking().Where(a => !a.IsHidden && a.Type != ActivityType.System)
            .OrderBy(a => a.Id).Select(a => new ActivitySignupOffer(a.Id, a.Type, a.Title, a.TitleEnglish,
                a.DescriptionDanish, a.DescriptionEnglish, a.CanSignUp, a.IsTimeExclusive, a.GameMastersPerTeam,
                a.MinAge, a.WordPressId, a.PlayerLanguage, a.GameMasterLanguage, a.MaxSignups, a.MaxPlayersPerTeam,
                a.ContentWarningsDanish, a.ContentWarningsEnglish)).ToListAsync(ct);

    public async Task<IReadOnlyList<ActivitySignupRunFact>> ReadRunsAsync(int? excludedParticipantId, CancellationToken ct) =>
        await db.Schedules.AsNoTracking().Where(schedule => schedule.CancelledAt == null
                && !schedule.Activity.IsHidden && schedule.Activity.Type != ActivityType.System)
            .Select(schedule => new ActivitySignupRunFact(schedule.Id, schedule.ActivityId, schedule.Activity.MinAge,
                schedule.Activity.GameMastersPerTeam, schedule.Activity.Price, schedule.Activity.MaxSignups, schedule.Activity.Type,
                schedule.Activity.CanSignUp, schedule.Activity.IsTimeExclusive, schedule.Activity.GameMasterLanguage,
                schedule.Activity.MaxPlayersPerTeam, schedule.StartTime, schedule.EndTime,
                schedule.AdditionalBlocks.OrderBy(block => block.StartTime)
                    .Select(block => new ScheduleWindow(block.StartTime, block.EndTime)).ToList(),
                schedule.Signups.Count(signup => signup.Role == RunSeatRole.Player && !signup.Participant.IsAnnulled
                    && signup.ParticipantId != excludedParticipantId))).ToListAsync(ct);

    public Task LockRunsAsync(IEnumerable<int> scheduleIds, CancellationToken ct) => ScheduleWriteLock.LockAsync(db, scheduleIds, ct);

    // Stage against the caller's reviewed tracked rows, leaving hidden/cancelled wishes and unreviewed rows alone.
    public void StageReviewedWishes(int participantId, IReadOnlyCollection<ReviewedActivityWish> reviewed,
        IReadOnlySet<int> offeredScheduleIds, IReadOnlyList<ActivitySignupWish> wanted)
    {
        var before = reviewed.ToHashSet();
        var current = db.ScheduleSignups.Local.Where(row => row.ParticipantId == participantId
            && before.Contains(new(row.ScheduleId, row.Role))).ToList();
        if (current.Count != before.Count) throw new InvalidOperationException("Reviewed activity wishes must be loaded in the caller's scope.");
        var requested = new Dictionary<ReviewedActivityWish, int>();
        foreach (var wish in wanted) requested.TryAdd(new(wish.ScheduleId, wish.Role), wish.Priority);
        foreach (var row in current.Where(row => offeredScheduleIds.Contains(row.ScheduleId)))
        {
            if (requested.TryGetValue(new(row.ScheduleId, row.Role), out var priority)) row.Priority = priority;
            else db.ScheduleSignups.Remove(row);
        }
        foreach (var (key, priority) in requested.Where(wish => !before.Contains(wish.Key)))
            db.ScheduleSignups.Add(new ScheduleSignup { ParticipantId = participantId, ScheduleId = key.ScheduleId, Role = key.Role, Priority = priority });
    }
}
