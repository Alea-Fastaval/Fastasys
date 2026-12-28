using Fastasys.ApiService.Contracts;
using Fastasys.Persistence;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.Security.Claims;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using static Fastasys.Persistence.AuditChange;

namespace Fastasys.ApiService.Data;

internal static class CommittedAudit
{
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

    public static AuditChange[] Capture(ChangeTracker tracker)
    {
        var result = ParticipantAudit.Capture(tracker).ToList();
        foreach (var entry in tracker.Entries())
        {
            if (entry.Entity is ParticipantProfileData) continue;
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
                User
                    when entry.State == EntityState.Modified
                        && entry
                            .Properties.Where(property => property.IsModified)
                            .All(property => property.Metadata.Name == nameof(User.LastLoginAt)) => null,
                User => "user",
                Role => "role",
                UserRole => "userRole",
                RolePrivilege => "rolePrivilege",
                _ => null,
            };
            if (target is not null)
                result.Add(new AuditChange(target, entry, action, action == Create ? "" : Key(entry), CaptureFields(entry, target)));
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
            _ => [],
        };
        return ModifiedFields(entry, allowed);
    }

    // Keep this vocabulary deliberate: the event explains what happened without retaining values.
    private static string UpdateAction(EntityEntry entry) =>
        entry.Entity switch
        {
            User when entry.Property(nameof(User.IsActive)).IsModified => "accountStatus",
            User when entry.Property(nameof(User.PasswordHash)).IsModified => "passwordChanged",
            _ => Update,
        };

}
