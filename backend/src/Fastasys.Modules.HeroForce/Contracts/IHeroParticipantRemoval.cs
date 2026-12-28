using System.Data.Common;

namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

public interface IHeroParticipantRemoval
{
    Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct);
}
