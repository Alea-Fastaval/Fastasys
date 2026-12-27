using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Profile;

internal sealed class ParticipantEligibility(FastasysDbContext db) : IParticipantEligibility
{
    public async Task<ParticipantHandoutFact?> ReadHandoutIdentityAsync(int participantId, CancellationToken ct)
    {
        var person = await db.Participants.AsNoTracking().Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == participantId, ct);
        return person is null ? null : new(person.Id, person.DisplayName(), person.Category.Name, person.IsAnnulled, person.CheckedInAt != null);
    }

    public Task<bool> ExistsAsync(int participantId, CancellationToken ct) =>
        db.Participants.AnyAsync(p => p.Id == participantId, ct);

    public async Task<ActiveParticipantFact?> ReadActiveIdentityAsync(int participantId, CancellationToken ct)
    {
        var person = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId && !p.IsAnnulled, ct);
        return person is null ? null : new(person.Id, person.DisplayName());
    }

    public Task<bool> IsActiveAsync(int participantId, CancellationToken ct) =>
        db.Participants.AnyAsync(p => p.Id == participantId && !p.IsAnnulled, ct);

    public Task<int> CountActiveAsync(IReadOnlyCollection<int> participantIds, CancellationToken ct) =>
        db.Participants.CountAsync(p => participantIds.Contains(p.Id) && !p.IsAnnulled, ct);
}
