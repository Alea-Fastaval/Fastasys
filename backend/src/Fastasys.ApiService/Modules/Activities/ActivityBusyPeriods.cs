using Fastasys.Modules.Activities;
using Fastasys.ApiService.Modules.Activities.Programme;
using Fastasys.ApiService.Modules.Activities.Karma;
using Fastasys.ApiService.ReadProjections.Activities;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Activities;

internal sealed class ActivityBusyPeriods(FastasysDbContext db) : IActivityBusyPeriods
{
    public async Task<IReadOnlyList<ActivityBusyPeriod>> ReadActiveAsync(int participantId, CancellationToken ct)
    {
        // Use the caller's scoped DbContext and transaction. The legacy reader includes
        // assigned seats, designer duties and automatic spots.
        var participant = await db.Participants.AsNoTracking().Where(p => p.Id == participantId)
            .Select(p => new ParticipantSpotIdentity(p.Id, p.OrganizerAreaId, p.GameActivityId)).SingleOrDefaultAsync(ct);
        if (participant is null)
            return [];

        var spots = await ParticipantSpots.LoadAsync(db, participant);
        var groupedSchedules = await db.JuniorSignupGroupMembers.AsNoTracking().Where(member => member.Schedule.Runs
            .Any(run => run.Seats.Any(seat => seat.ParticipantId == participantId)))
            .Select(member => member.ScheduleId).ToArrayAsync(ct);
        return ParticipantSpots.BusyPeriods(spots.Where(s => !s.IsCancelled)
            .Select(spot => spot.ScheduleId is int schedule && groupedSchedules.Contains(schedule)
                ? spot with { IsTimeExclusive = true } : spot), includeAllGames: true)
            .Select(s => new ActivityBusyPeriod(s.Start, s.End))
            .ToArray();
    }
}

internal sealed class ActivityGameLookup(FastasysDbContext db) : IActivityGameLookup
{
    public Task<bool> IsScenarioOrBoardGameAsync(int id) =>
        db.Activities.AnyAsync(a => a.Id == id && (a.Type == ActivityType.BoardGame || a.Type == ActivityType.Scenario));
}

internal static class ActivitiesModule
{
    public static IServiceCollection AddActivitiesModule(this IServiceCollection services) =>
        services.AddActivitiesPersistence()
            .AddScoped<IActivityBusyPeriods, ActivityBusyPeriods>()
            .AddScoped<IActivityGameLookup, ActivityGameLookup>()
            .AddScoped<IActivitySignupFacts, ActivitySignupFacts>()
            .AddScoped<IActivityPriceFacts, ActivityPriceFacts>()
            .AddScoped<IActivityProgrammeFacts, ActivityProgrammeFacts>()
            .AddScoped<KarmaService>()
            .AddScoped<IActivityScheduleReferences, ActivityScheduleReferences>();
}
