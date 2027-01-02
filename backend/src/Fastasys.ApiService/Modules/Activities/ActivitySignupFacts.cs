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
                && (schedule.Visibility == null || schedule.Visibility.ShowInSignup)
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
}
