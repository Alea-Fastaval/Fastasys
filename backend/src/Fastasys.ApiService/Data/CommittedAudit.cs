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
    internal sealed record Change(string Type, EntityEntry Entry, string Action, string OriginalKey)
    {
        public AuditEntry ToAudit(int actor, DateTime now) =>
            new()
            {
                OccurredAtUtc = now,
                ActorUserId = actor,
                TargetType = Type,
                TargetId = Action == Create ? Key(Entry) : OriginalKey,
                Action = Action,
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
                result.Add(new Change(target, entry, action, action == Create ? "" : Key(entry)));
            if (
                entry.Entity is Participant
                && entry.State == EntityState.Modified
                && action != Update
                && entry.Property(nameof(Participant.AmountPaid)).IsModified
            )
                result.Add(new Change("participantPayment", entry, Update, Key(entry)));
        }
        return [.. result];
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
