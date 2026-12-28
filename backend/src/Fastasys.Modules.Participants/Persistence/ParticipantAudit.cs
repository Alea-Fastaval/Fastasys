using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using static Fastasys.Persistence.AuditChange;

namespace Fastasys.ApiService.Data;

public static class ParticipantAudit
{
    private const string Create = "create";
    private const string Update = "update";
    private const string Delete = "delete";

    public static AuditChange[] Capture(ChangeTracker tracker)
    {
        var result = new List<AuditChange>();
        foreach (var entry in tracker.Entries())
        {
            if (entry.Entity is not ParticipantProfileData) continue;
            var action = entry.State switch
            {
                EntityState.Added => Create,
                EntityState.Modified => UpdateAction(entry),
                EntityState.Deleted => Delete,
                _ => null,
            };
            if (action is null) continue;
            var target = entry.State == EntityState.Modified && action == Update
                && entry.Property(nameof(ParticipantProfileData.AmountPaid)).IsModified ? "participantPayment" : "participant";
            result.Add(new AuditChange(target, entry, action, action == Create ? "" : Key(entry), CaptureFields(entry, target)));
            if (target == "participantPayment" && CaptureFields(entry, "participant") is { } profileFields)
                result.Add(new AuditChange("participant", entry, Update, Key(entry), profileFields));
            if (entry.State == EntityState.Modified && action != Update && entry.Property(nameof(ParticipantProfileData.AmountPaid)).IsModified)
                result.Add(new AuditChange("participantPayment", entry, Update, Key(entry), CaptureFields(entry, "participantPayment")));
        }
        return [.. result];
    }

    private static string[]? CaptureFields(EntityEntry entry, string target)
    {
        if (entry.State != EntityState.Modified) return null;
        (string Property, string Label)[] allowed = entry.Entity switch
        {
            ParticipantProfileData when target == "participantPayment" => [(nameof(ParticipantProfileData.AmountPaid), "amountPaid")],
            ParticipantProfileData =>
            [
                (nameof(ParticipantProfileData.FirstName), "firstName"),
                (nameof(ParticipantProfileData.LastName), "lastName"),
                (nameof(ParticipantProfileData.Nickname), "nickname"),
                (nameof(ParticipantProfileData.BirthDate), "birthDate"),
                (nameof(ParticipantProfileData.Email), "email"),
                (nameof(ParticipantProfileData.PhoneNumber), "phone"),
                (nameof(ParticipantProfileData.CategoryId), "category"),
                (nameof(ParticipantProfileData.OrganizerAreaId), "organizerArea"),
                (nameof(ParticipantProfileData.PreferredLanguage), "preferredLanguage"),
                (nameof(ParticipantProfileData.PhotoConsent), "photoConsent"),
            ],
            _ => [],
        };
        return ModifiedFields(entry, allowed);
    }

    private static string UpdateAction(EntityEntry entry) => entry.Entity switch
    {
        ParticipantProfileData when entry.Property(nameof(ParticipantProfileData.CheckedInAt)).IsModified => "checkInChanged",
        ParticipantProfileData when entry.Property(nameof(ParticipantProfileData.IsAnnulled)).IsModified => "signupState",
        ParticipantProfileData when entry.Property(nameof(ParticipantProfileData.PasswordHash)).IsModified => "passwordChanged",
        _ => Update,
    };
}
