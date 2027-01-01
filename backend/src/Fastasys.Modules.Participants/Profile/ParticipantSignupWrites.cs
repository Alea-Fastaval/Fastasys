using System.Globalization;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Profile;

internal sealed class ParticipantSignupWrites(ParticipantsDbContext db) : IParticipantSignupWrites
{
    public async Task<ParticipantSignupIdentity> VerifyIdAsync(int? id, string? password, DateTime now, CancellationToken ct)
    {
        var candidates = id is int participantId ? await db.Participants.Where(p => p.Id == participantId).ToListAsync(ct) : [];
        return await VerifyAsync(candidates, password, now, ct);
    }

    public async Task<ParticipantSignupIdentity> VerifyIdentifierAsync(string identifier, string? password, DateTime now, CancellationToken ct)
    {
        List<Participant> candidates;
        if (int.TryParse(identifier, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            candidates = await db.Participants.Where(p => p.Id == number).ToListAsync(ct);
        else
        {
            var email = identifier.ToLowerInvariant();
            candidates = await db.Participants.Where(p => p.Email.ToLower() == email).OrderBy(p => p.Id).ToListAsync(ct);
        }
        return await VerifyAsync(candidates, password, now, ct);
    }

    private async Task<ParticipantSignupIdentity> VerifyAsync(List<Participant> candidates, string? password, DateTime now, CancellationToken ct)
    {
        var (check, found) = ParticipantPasswords.Verify(candidates, password, now);
        await db.SaveChangesAsync(ct);
        return found != null ? new(ParticipantSignupAuthentication.Verified, found.Id) { CredentialVersion = ParticipantCodeRecoverySecurity.Version(found) }
            : new(check == ParticipantPasswords.Check.Locked ? ParticipantSignupAuthentication.Locked : ParticipantSignupAuthentication.Wrong);
    }
}
