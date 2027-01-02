using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Fastasys.Modules.Activities.Persistence;

internal static class ActivityAudit
{
    internal static AuditChange[] Capture(ChangeTracker tracker)
    {
        var changes = new List<AuditChange>();
        foreach (var entry in tracker.Entries())
        {
            var action = entry.State switch
            {
                EntityState.Added => "create",
                EntityState.Modified when entry.Entity is Schedule && entry.Property(nameof(Schedule.CancelledAt)).IsModified => "scheduleStatus",
                EntityState.Modified => "update",
                EntityState.Deleted => "delete",
                _ => null,
            };
            var target = entry.Entity switch
            {
                Activity => "activity",
                ActivityArtwork => "activityArtwork",
                ProgrammePublication => "programmePublication",
                ScheduleVisibility => "scheduleVisibility",
                JuniorSignupGroup => "juniorSignupGroup",
                JuniorSignupGroupMember => "juniorSignupMember",
                Schedule => "schedule",
                Run => "team",
                RunSeat => "teamSeat",
                _ => null,
            };
            if (action is null || target is null) continue;
            (string Property, string Label)[] allowed = entry.Entity switch
            {
                Activity =>
                [
                    (nameof(Activity.Title), "title"),
                    (nameof(Activity.TitleEnglish), "titleEnglish"),
                    (nameof(Activity.Type), "type"),
                    (nameof(Activity.DurationHours), "duration"),
                    (nameof(Activity.MinAge), "minAge"),
        (nameof(Activity.MaxAge), "maxAge"),
                    (nameof(Activity.MaxSignups), "maxSignups"),
                    (nameof(Activity.CanSignUp), "canSignUp"),
                    (nameof(Activity.IsHidden), "visibility"),
                    (nameof(Activity.MinPlayersPerTeam), "minPlayers"),
                    (nameof(Activity.MaxPlayersPerTeam), "maxPlayers"),
                    (nameof(Activity.GameMastersPerTeam), "gameMasters"),
                ],
                JuniorSignupGroup =>
                [
                    (nameof(JuniorSignupGroup.ConventionDay), "conventionDay"),
                    (nameof(JuniorSignupGroup.MaxPlayerWishes), "maxPlayerWishes"),
                ],
                JuniorSignupGroupMember =>
                [
                    (nameof(JuniorSignupGroupMember.GroupId), "group"),
                ],
                ScheduleVisibility =>
                [
                    (nameof(ScheduleVisibility.ShowInSignup), "signupVisibility"),
                    (nameof(ScheduleVisibility.ShowInProgramme), "programmeVisibility"),
                ],
                Schedule =>
                [
                    (nameof(Schedule.StartTime), "startTime"),
                    (nameof(Schedule.EndTime), "endTime"),
                    (nameof(Schedule.RoomId), "room"),
                    (nameof(Schedule.BriefingStartTime), "briefingTime"),
                    (nameof(Schedule.BriefingRoomId), "briefingRoom"),
                ],
                Run =>
                [
                    (nameof(Run.Number), "teamNumber"),
                    (nameof(Run.RoomId), "room"),
                ],
                RunSeat =>
                [
                    (nameof(RunSeat.Role), "role"),
                    (nameof(RunSeat.ParticipantId), "participant"),
                ],
                _ => [],
            };
            changes.Add(new(target, entry, action, action == "create" ? "" : AuditChange.Key(entry), AuditChange.ModifiedFields(entry, allowed)));
        }
        return [.. changes];
    }
}
