using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Activities.Domain;
using Fastasys.ApiService.Modules.Activities.Schedules;

namespace Fastasys.ApiService.Modules.Activities.Programme;

internal static class JuniorAssignmentRules
{
    internal static bool RequiresTime(Activity activity) => RequiresTime(activity.Type, activity.IsTimeExclusive);

    internal static bool RequiresTime(ActivityType? type, bool exclusive) =>
        exclusive || type is ActivityType.Junior or ActivityType.Scenario or ActivityType.BoardGame;

    internal static bool Overlaps(Schedule schedule, IEnumerable<ParticipantSpot> spots) =>
        ScheduleTiming.Windows(schedule).Any(window => spots.Any(spot =>
            (spot.AdditionalBlocks ?? []).Select(block => (block.StartsAt, block.EndsAt))
            .Prepend((spot.Start, spot.End)).Any(other => RunRules.Overlaps(window.Start, window.End, other.Item1, other.Item2))));

    internal static bool Overlaps(Schedule first, Schedule second) =>
        ScheduleTiming.Windows(first).Any(window => ScheduleTiming.Windows(second)
            .Any(other => RunRules.Overlaps(window.Start, window.End, other.Start, other.End)));
}
