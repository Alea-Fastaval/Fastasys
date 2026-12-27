using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Activities.Wishes;

namespace Fastasys.ApiService.Modules.Activities.Programme;

internal sealed class ActivityProgrammeFacts(FastasysDbContext db) : IActivityProgrammeFacts
{
    public async Task<IReadOnlyList<ParticipantActivityDto>> ReadActivitiesAsync(ParticipantSpotIdentity participant) =>
        (await ParticipantSpots.LoadAsync(db, participant))
            .Select(s => new ParticipantActivityDto(
                s.ActivityId, s.Title, s.Start, s.End, s.Role, s.RunId, s.RunNumber, s.RoomName, s.RoomLocation))
            .ToList();

    public async Task<IReadOnlyList<ParticipantActivitySignupDto>> ReadWishesAsync(int participantId) =>
        (await ParticipantSignupRows.LoadAsync(db, participantId)).Select(s => s.ToDto()).ToList();
}
