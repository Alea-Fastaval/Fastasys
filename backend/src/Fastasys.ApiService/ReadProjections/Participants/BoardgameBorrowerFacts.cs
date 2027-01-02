using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Boardgames.Contracts;

namespace Fastasys.ApiService.ReadProjections.Participants;

internal sealed class BoardgameBorrowerFacts(IParticipantEligibility participants) : IBoardgameBorrowers
{
    public Task<bool> ExistsAsync(int participantId, CancellationToken ct) => participants.ExistsAsync(participantId, ct);
}
