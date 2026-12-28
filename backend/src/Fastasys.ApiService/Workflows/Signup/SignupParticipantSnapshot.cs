using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Workflows.Signup;

// The legacy evaluator applies form fields to a participant snapshot, detached for review/load,
// tracked for confirmation. The shared EF aggregate is an explicit transitional composition seam.
public sealed class SignupParticipantSnapshot(FastasysDbContext db, IParticipantCoreWrites writes)
{
    public Task<Participant?> FindAsync(int id, bool tracked, CancellationToken ct) =>
        SignupPrefill.WithSignup(tracked ? db.Participants : db.Participants.AsNoTracking())
            .SingleOrDefaultAsync(p => p.Id == id, ct);

    public Task<Participant> ReadAsync(int id, bool tracked, CancellationToken ct) =>
        SignupPrefill.WithSignup(tracked ? db.Participants : db.Participants.AsNoTracking())
            .SingleAsync(p => p.Id == id, ct);

    public async Task<string> InsertAsync(Participant participant, DateTime now, DbTransaction? transaction, CancellationToken ct)
    {
        var result = await writes.InsertSignupAsync(participant, now, transaction, ct);
        participant.Id = result.Id;
        participant.PasswordHash = result.PasswordHash;
        participant.CreatedAt = now;
        return result.Password;
    }

    public async Task SaveConfirmedAsync(Participant participant, DbTransaction? transaction, CancellationToken ct)
    {
        db.ChangeTracker.DetectChanges();
        var entry = db.Entry(participant);
        var fields = entry.Properties.Where(property => property.IsModified)
            .ToDictionary(property => property.Metadata.Name, property => property.CurrentValue);
        await writes.ConfirmSignupAsync(participant.Id, fields, entry.Property(p => p.AmountPaid).OriginalValue,
            entry.Property(p => p.CheckedInAt).OriginalValue, transaction, ct);
        // Keep loaded legacy child projections available for the cross-owner review while preventing a second scalar save.
        entry.State = EntityState.Unchanged;
    }
}
