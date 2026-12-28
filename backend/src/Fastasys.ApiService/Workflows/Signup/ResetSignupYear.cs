using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Signup.Administration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.ApiService.Workflows.Signup;

// Existing explicitly authorized Admin-only edition cleanup. The caller confirms before invoking.
// One database transaction preserves cascades and retention of non-participant sales.
public sealed class ResetSignupYear(FastasysDbContext db, IOutletSalesHistory sales, IHeroYearResetWrites heroes, IActivityRunWrites activities, IParticipantCoreWrites participantWrites, ISignupSubmissionStore signupSubmissions)
{
    public async Task<ResetSignupResultDto> ExecuteAsync(CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
        // What the database doesn't remove with the participants: the run seats (restricted), the hero force shifts
        // (no foreign key), the signups that never became a participant, and the shop's sales, which are kept without
        // the participant. The previous system deleted the seats, the shifts and the signups too; it didn't touch the sales.
        await activities.ClearSeatsAsync(transaction?.GetDbTransaction(), ct);
        await heroes.ClearAssignmentsAsync(transaction?.GetDbTransaction(), ct);
        var submissions = await signupSubmissions.ClearAsync(transaction?.GetDbTransaction(), ct);
        await sales.DetachParticipantLinksAsync(transaction?.GetDbTransaction(), ct);

        // The database's cascade delete removes the rest with them: tickets, signup wishes, meals with their
        // handouts and offers, wear orders, hero force availability, ID photos, payments and board game loans.
        // New participants are numbered from 1 again (ParticipantRules.LowestFreeId), as after the previous system's
        // "AUTO_INCREMENT = 1".
        var count = await db.Participants.CountAsync(ct);

        // Both owners participate in this transaction, so either both changes commit or neither does.
        await db.SaveChangesAsync(ct);
        await participantWrites.ClearAsync(transaction?.GetDbTransaction(), ct);
        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);

        return new(count, submissions);
    }
}
