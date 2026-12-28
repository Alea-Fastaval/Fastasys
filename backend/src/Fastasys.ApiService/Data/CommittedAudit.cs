using System.Globalization;
using System.Security.Claims;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Fastasys.ApiService.Data;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AuditChangesAttribute : Attribute;

internal static class CommittedAudit
{
    internal sealed record Change(string Type, EntityEntry Entry, string Action, string OriginalKey, string[]? ChangedFields)
    {
        public AuditEntry ToAudit(int actor, DateTime now) =>
            new()
            {
                OccurredAtUtc = now,
                ActorUserId = actor,
                TargetType = Type,
                TargetId = Action == Create ? Key(Entry) : OriginalKey,
                Action = Action,
                ChangedFields = ChangedFields,
            };
    }

    public static int? Actor(HttpContext? http)
    {
        // Public signup, background jobs and access preview are not authenticated staff writes.
        if (
            http?.GetEndpoint()?.Metadata.GetMetadata<AuditChangesAttribute>() is null
            || http.Request.Headers.ContainsKey(AccessPreview.Header)
            || http.User.Identity?.IsAuthenticated != true
            || !int.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)
        )
            return null;
        return actor > 0 ? actor : null;
    }

    public const string LodgingAssignmentType = "lodgingAssignment";
    private const string Create = "create";
    private const string Update = "update";
    private const string Delete = "delete";

    public static Change[] Capture(ChangeTracker tracker)
    {
        var result = new List<Change>();
        foreach (var entry in tracker.Entries())
        {
            var action = entry.State switch
            {
                EntityState.Added => Create,
                EntityState.Modified => UpdateAction(entry),
                EntityState.Deleted => Delete,
                _ => null,
            };
            if (action is null)
                continue;
            var target = entry.Entity switch
            {
                Participant
                    when entry.State == EntityState.Modified
                        && action == Update
                        && entry.Property(nameof(Participant.AmountPaid)).IsModified => "participantPayment",
                Participant => "participant",
                Activity => "activity",
                ActivityArtwork => "activityArtwork",
                Schedule => "schedule",
                Room => "room",
                LodgingAssignment => LodgingAssignmentType,
                RoomAttributeDefinition => "roomAttribute",
                RoomAttributeValue => "roomAttributeValue",
                RoomAttachment => "roomAttachment",
                VenueRoomMap => "venueRoomMap",
                Run => "team",
                RunSeat => "teamSeat",
                User
                    when entry.State == EntityState.Modified
                        && entry
                            .Properties.Where(property => property.IsModified)
                            .All(property => property.Metadata.Name == nameof(User.LastLoginAt)) => null,
                User => "user",
                Role => "role",
                UserRole => "userRole",
                RolePrivilege => "rolePrivilege",
                Payment => "payment",
                ParticipantBankPayment => "bankPayment",
                _ => null,
            };
            if (target is not null)
                result.Add(new Change(target, entry, action, action == Create ? "" : Key(entry), CaptureFields(entry, target)));
            // Legacy profile edits can stage the payment and profile together. Keep the existing payment event,
            // and record a separate participant change only for genuine allowlisted profile changes.
            if (target == "participantPayment" && CaptureFields(entry, "participant") is { } profileFields)
                result.Add(new Change("participant", entry, Update, Key(entry), profileFields));
            if (
                entry.Entity is Participant
                && entry.State == EntityState.Modified
                && action != Update
                && entry.Property(nameof(Participant.AmountPaid)).IsModified
            )
                result.Add(new Change("participantPayment", entry, Update, Key(entry), CaptureFields(entry, "participantPayment")));
        }
        return [.. result];
    }

    // Stable identifiers only. Never copy values, arbitrary property names, credentials or sensitive note content.
    // Capture before the first save, because EF accepts tracked changes after that save.
    private static string[]? CaptureFields(EntityEntry entry, string target)
    {
        if (entry.State != EntityState.Modified)
            return null;

        (string Property, string Label)[] allowed = entry.Entity switch
        {
            Participant when target == "participantPayment" => [(nameof(Participant.AmountPaid), "amountPaid")],
            Participant =>
            [
                (nameof(Participant.FirstName), "firstName"),
                (nameof(Participant.LastName), "lastName"),
                (nameof(Participant.Nickname), "nickname"),
                (nameof(Participant.BirthDate), "birthDate"),
                (nameof(Participant.Email), "email"),
                (nameof(Participant.PhoneNumber), "phone"),
                (nameof(Participant.CategoryId), "category"),
                (nameof(Participant.OrganizerAreaId), "organizerArea"),
                (nameof(Participant.PreferredLanguage), "preferredLanguage"),
                (nameof(Participant.PhotoConsent), "photoConsent"),
            ],
            Activity =>
            [
                (nameof(Activity.Title), "title"),
                (nameof(Activity.TitleEnglish), "titleEnglish"),
                (nameof(Activity.Type), "type"),
                (nameof(Activity.DurationHours), "duration"),
                (nameof(Activity.MinAge), "minAge"),
                (nameof(Activity.MaxSignups), "maxSignups"),
                (nameof(Activity.CanSignUp), "canSignUp"),
                (nameof(Activity.IsHidden), "visibility"),
                (nameof(Activity.MinPlayersPerTeam), "minPlayers"),
                (nameof(Activity.MaxPlayersPerTeam), "maxPlayers"),
                (nameof(Activity.GameMastersPerTeam), "gameMasters"),
            ],
            Schedule =>
            [
                (nameof(Schedule.StartTime), "startTime"),
                (nameof(Schedule.EndTime), "endTime"),
                (nameof(Schedule.RoomId), "room"),
                (nameof(Schedule.BriefingStartTime), "briefingTime"),
                (nameof(Schedule.BriefingRoomId), "briefingRoom"),
            ],
            Room =>
            [
                (nameof(Room.Name), "name"),
                (nameof(Room.Location), "location"),
                (nameof(Room.Capacity), "capacity"),
                (nameof(Room.SleepingCapacity), "sleepingCapacity"),
                (nameof(Room.AllowsSleeping), "allowsSleeping"),
                (nameof(Room.IsBookable), "bookable"),
                (nameof(Room.Description), "description"),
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
            LodgingAssignment =>
            [
                (nameof(LodgingAssignment.RoomId), "room"),
            ],
            User =>
            [
                (nameof(User.Username), "username"),
                (nameof(User.FirstName), "firstName"),
                (nameof(User.LastName), "lastName"),
                (nameof(User.Email), "email"),
            ],
            Role =>
            [
                (nameof(Role.Name), "name"),
                (nameof(Role.Description), "description"),
            ],
            RoomAttributeDefinition =>
            [
                (nameof(RoomAttributeDefinition.Name), "name"),
                (nameof(RoomAttributeDefinition.Type), "type"),
                (nameof(RoomAttributeDefinition.OptionsJson), "options"),
            ],
            RoomAttributeValue =>
            [
                (nameof(RoomAttributeValue.BooleanValue), "attributeValue"),
                (nameof(RoomAttributeValue.IntegerValue), "attributeValue"),
                (nameof(RoomAttributeValue.TextValue), "attributeValue"),
            ],
            _ => [],
        };
        var labels = allowed
            .Where(item =>
            {
                var property = entry.Property(item.Property);
                return property.IsModified && !Equals(property.OriginalValue, property.CurrentValue);
            })
            .Select(item => item.Label)
            .Distinct()
            .ToArray();
        return labels.Length == 0 ? null : labels;
    }

    // Keep this vocabulary deliberate: the event explains what happened without retaining values.
    private static string UpdateAction(EntityEntry entry) =>
        entry.Entity switch
        {
            Participant when entry.Property(nameof(Participant.CheckedInAt)).IsModified => "checkInChanged",
            Participant when entry.Property(nameof(Participant.IsAnnulled)).IsModified => "signupState",
            Participant when entry.Property(nameof(Participant.PasswordHash)).IsModified => "passwordChanged",
            User when entry.Property(nameof(User.IsActive)).IsModified => "accountStatus",
            User when entry.Property(nameof(User.PasswordHash)).IsModified => "passwordChanged",
            Schedule when entry.Property(nameof(Schedule.CancelledAt)).IsModified => "scheduleStatus",
            _ => Update,
        };

    private static string Key(EntityEntry entry) =>
        string.Join(
            "/",
            entry
                .Metadata.FindPrimaryKey()!
                .Properties.Select(key =>
                    entry.Property(key.Name).CurrentValue switch
                    {
                        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        var value => Convert.ToString(value, CultureInfo.InvariantCulture),
                    }
                )
        );
}
