using System.Globalization;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Profile;

internal sealed class ParticipantSignupWrites(FastasysDbContext db) : IParticipantSignupWrites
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
        return found != null ? new(ParticipantSignupAuthentication.Verified, found.Id)
            : new(check == ParticipantPasswords.Check.Locked ? ParticipantSignupAuthentication.Locked : ParticipantSignupAuthentication.Wrong);
    }

    public void StageConfirmedMetadata(int participantId, DateTime nowUtc, decimal originalPrice, bool gdprAccepted, int? knowsFastavalFrom)
    {
        var participant = db.Participants.Local.Single(p => p.Id == participantId);
        participant.SignedUpAt = nowUtc;
        participant.UpdatedAt = nowUtc;
        participant.OriginalPrice = originalPrice;
        if (gdprAccepted) participant.GdprAcceptedAt = nowUtc;
        if (knowsFastavalFrom is int source) participant.KnowsFastavalFrom = source;
    }
}
