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
                a.ContentWarningsDanish, a.ContentWarningsEnglish, a.MaxAge)).ToListAsync(ct);

    public async Task<IReadOnlyList<ActivitySignupRunFact>> ReadRunsAsync(int? excludedParticipantId, CancellationToken ct) =>
        await db.Schedules.AsNoTracking().Where(schedule => schedule.CancelledAt == null
                && (schedule.Visibility == null || schedule.Visibility.ShowInSignup)
                && !schedule.Activity.IsHidden && schedule.Activity.Type != ActivityType.System)
            .Select(schedule => new ActivitySignupRunFact(schedule.Id, schedule.ActivityId, schedule.Activity.MinAge,
                schedule.Activity.GameMastersPerTeam, schedule.Activity.Price, schedule.Activity.MaxSignups, schedule.Activity.Type,
                schedule.Activity.CanSignUp, schedule.Activity.IsTimeExclusive, schedule.Activity.GameMasterLanguage,
                schedule.Activity.MaxPlayersPerTeam, schedule.StartTime, schedule.EndTime,
                schedule.AdditionalBlocks.OrderBy(block => block.StartTime)
                    .Select(block => new ScheduleWindow(block.StartTime, block.EndTime)).ToList(),
                schedule.Signups.Count(signup => signup.Role == RunSeatRole.Player && !signup.Participant.IsAnnulled
                    && signup.ParticipantId != excludedParticipantId),
                db.JuniorSignupGroupMembers.Where(member => member.ScheduleId == schedule.Id)
                    .Select(member => (int?)member.GroupId).SingleOrDefault(), schedule.Activity.MaxAge, schedule.Runs.Count)).ToListAsync(ct);

    public async Task<IReadOnlyList<ActivitySignupGroupFact>> ReadJuniorSignupGroupsAsync(int? excludedParticipantId, CancellationToken ct) =>
        await db.JuniorSignupGroups.AsNoTracking().OrderBy(group => group.Id)
            .Select(group => new ActivitySignupGroupFact(group.Id, group.ActivityId, group.ConventionDay, group.MaxPlayerWishes,
                group.Wishes.Count(wish => wish.Role == RunSeatRole.Player && !wish.Participant.IsAnnulled
                    && wish.ParticipantId != excludedParticipantId),
                group.Members.OrderBy(member => member.ScheduleId).Select(member => member.ScheduleId).ToArray(),
                excludedParticipantId.HasValue && group.Members.Any(member => member.Schedule.CancelledAt == null
                    && member.Schedule.Runs.Any(run => run.Seats.Any(seat => seat.ParticipantId == excludedParticipantId))),
                group.Activity.JuniorSharedSignupPerDay))
            .ToListAsync(ct);

    // A signup reduction cannot silently discard ordinary wishes or assigned seats. Read through the Activities owner;
    // confirmation already holds the participant row, serializing staff seat allocation and the wish revision.
    public async Task<ActivitySignupRevisionFacts> ReadParticipantRevisionFactsAsync(int participantId, CancellationToken ct)
    {
        var assigned = await db.RunSeats.AsNoTracking().AnyAsync(seat => seat.ParticipantId == participantId, ct);
        var wishes = await db.ScheduleSignups.AsNoTracking().Where(wish => wish.ParticipantId == participantId)
            .Select(wish => wish.ScheduleId).Distinct().ToListAsync(ct);
        return new(assigned, wishes);
    }

    public async Task<bool> LockSignupChoicesAsync(IEnumerable<int> scheduleIds, IEnumerable<int> groupIds, CancellationToken ct)
    {
        var ids = groupIds.Distinct().Order().ToArray();
        if (ids.Length == 0)
        {
            await LockRunsAsync(scheduleIds, ct);
            return true;
        }

        // Lock actual occurrences first, then group rows. Membership edits must take the same occurrence locks.
        // Re-read after waiting: a concurrent membership change must require review, never a partial lock set.
        var before = await Members(ids, ct);
        await LockRunsAsync(scheduleIds.Concat(before.Select(member => member.ScheduleId)), ct);
        if (db.Database.IsNpgsql())
        {
            // Team writes lock the physical schedule; activity player-capacity edits lock the activity.
            // Take both before group rows so the reviewed derived capacity cannot change at confirmation.
            var activityIds = await db.JuniorSignupGroups.AsNoTracking().Where(group => ids.Contains(group.Id))
                .Select(group => group.ActivityId).Distinct().OrderBy(id => id).ToArrayAsync(ct);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM activities WHERE \"Id\" = ANY({activityIds}) ORDER BY \"Id\" FOR UPDATE", ct);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM junior_signup_groups WHERE \"Id\" = ANY({ids}) ORDER BY \"Id\" FOR UPDATE", ct);
        }

        var existing = await db.JuniorSignupGroups.AsNoTracking().CountAsync(group => ids.Contains(group.Id), ct);
        var after = await Members(ids, ct);
        return existing == ids.Length && before.SequenceEqual(after) && ids.All(id => after.Any(member => member.GroupId == id));
    }

    private async Task<(int GroupId, int ScheduleId)[]> Members(int[] ids, CancellationToken ct)
    {
        var rows = await db.JuniorSignupGroupMembers.AsNoTracking().Where(member => ids.Contains(member.GroupId))
            .OrderBy(member => member.GroupId).ThenBy(member => member.ScheduleId)
            .Select(member => new { member.GroupId, member.ScheduleId }).ToArrayAsync(ct);
        return rows.Select(member => (member.GroupId, member.ScheduleId)).ToArray();
    }

    public Task LockRunsAsync(IEnumerable<int> scheduleIds, CancellationToken ct) => ScheduleWriteLock.LockAsync(db, scheduleIds, ct);
}
