using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Workflows.Signup;

// The legacy evaluator applies form fields to a participant snapshot, detached for review/load,
// tracked for confirmation. The shared EF aggregate is an explicit transitional composition seam.
public sealed class SignupParticipantSnapshot(FastasysDbContext db)
{
    public Task<Participant?> FindAsync(int id, bool tracked, CancellationToken ct) =>
        SignupPrefill.WithSignup(tracked ? db.Participants : db.Participants.AsNoTracking())
            .SingleOrDefaultAsync(p => p.Id == id, ct);

    public Task<Participant> ReadAsync(int id, bool tracked, CancellationToken ct) =>
        SignupPrefill.WithSignup(tracked ? db.Participants : db.Participants.AsNoTracking())
            .SingleAsync(p => p.Id == id, ct);

    public async Task<string> InsertAsync(Participant participant, DateTime now, CancellationToken ct)
    {
        var password = ParticipantPasswords.Renew(participant);
        participant.CreatedAt = now;
        const int attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            var usedIds = await db.Participants.Select(p => p.Id).ToListAsync(ct);
            participant.Id = ParticipantRules.LowestFreeId(usedIds);
            db.Participants.Add(participant);
            try
            {
                await db.SaveChangesAsync(ct);
                return password;
            }
            catch (DbUpdateException) when (attempt < attempts)
            {
                db.Entry(participant).State = EntityState.Detached;
            }
        }
    }
}
