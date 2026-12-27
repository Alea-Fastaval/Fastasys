using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.HeroForce.Contracts;

namespace Fastasys.ApiService.Modules.HeroForce;

internal sealed class HeroParticipantRemoval(FastasysDbContext db) : IHeroParticipantRemoval
{
    public void StageRemoval(int participantId) =>
        db.ParticipantHeroAvailability.RemoveRange(db.ParticipantHeroAvailability.Where(a => a.ParticipantId == participantId));
}
