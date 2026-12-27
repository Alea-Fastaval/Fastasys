using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Profile;

internal sealed class ParticipantEligibility(FastasysDbContext db) : IParticipantEligibility
{
    public Task<bool> IsActiveAsync(int participantId, CancellationToken ct) =>
        db.Participants.AnyAsync(p => p.Id == participantId && !p.IsAnnulled, ct);

    public Task<int> CountActiveAsync(IReadOnlyCollection<int> participantIds, CancellationToken ct) =>
        db.Participants.CountAsync(p => participantIds.Contains(p.Id) && !p.IsAnnulled, ct);
}
