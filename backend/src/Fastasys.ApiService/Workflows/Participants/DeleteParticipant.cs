using Microsoft.EntityFrameworkCore.Storage;
using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.Modules.Participants.Photo;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Workflows.Participants;

// Composition of the existing participant lifecycle cleanup. Providers share this scoped DbContext
// and stage their own removals; only the coordinator commits.
public sealed class DeleteParticipant(FastasysDbContext db, IActivityRunWrites activities, IActivityWishWrites wishes, IParticipantPhotoOperations photos, IParticipantCoreWrites participantWrites, IHeroParticipantRemoval heroes, ITicketAssignmentWrites tickets, IWearSignupWrites wear, IPaymentLedgerFacts payments)
{
    public async Task<ProfileWriteResult> ExecuteAsync(int id)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync() : null;
        // A hosted reservation's FK acquisition must not race the deletion of its participant.
        // Lock the participant before checking for unresolved provider attempts.
        var participant = db.Database.IsNpgsql()
            ? await db.Participants.FromSqlInterpolated($"""SELECT * FROM participants WHERE "Id" = {id} FOR UPDATE""").AsNoTracking().SingleOrDefaultAsync()
            : await db.Participants.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id);
        if (participant == null) return new(ProfileWriteOutcome.NotFound, id, "Participant not found");
        if (!participant.IsAnnulled) return new(ProfileWriteOutcome.Conflict, id, "Only annulled participants can be deleted");
        if (await payments.HasOpenHostedPaymentAsync(id))
            return new(ProfileWriteOutcome.Conflict, id, "Participant has an unresolved hosted payment and cannot be deleted.");
        if (await payments.HasAuditedPaymentsAsync(id))
            return new(ProfileWriteOutcome.Conflict, id, "Participant has an audited payment history and cannot be deleted.");

        // Meals go with the participant through the database's cascade delete, unchanged.
        try
        {
            await photos.RemoveAsync(id, transaction?.GetDbTransaction(), default);
            await activities.RemoveParticipantAsync(id, transaction?.GetDbTransaction(), default);
            await wishes.RemoveParticipantAsync(id, transaction?.GetDbTransaction(), default);
            await heroes.RemoveAsync(id, transaction?.GetDbTransaction(), default);
            await tickets.RemoveAsync(id, transaction?.GetDbTransaction(), default);
            await wear.RemoveAsync(id, transaction?.GetDbTransaction(), default);
            await participantWrites.RemoveAsync(id, transaction?.GetDbTransaction(), default);
            await db.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
        }
        catch (DbUpdateException) { return new(ProfileWriteOutcome.Conflict, id, "Could not delete the participant"); }
        return new(ProfileWriteOutcome.Saved, id);
    }
}
