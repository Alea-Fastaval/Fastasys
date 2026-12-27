using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;

namespace Fastasys.ApiService.ReadProjections.Activities;

internal sealed record ActivityParticipantFacts(int Id, int? OrganizerAreaId, int? GameActivityId, bool IsAnnulled, bool IsActivityLocked)
{
    public ParticipantSpotIdentity SpotIdentity => new(Id, OrganizerAreaId, GameActivityId);

    public static IQueryable<ActivityParticipantFacts> From(IQueryable<Participant> people) =>
        people.Select(p => new ActivityParticipantFacts(p.Id, p.OrganizerAreaId, p.GameActivityId, p.IsAnnulled, p.IsActivityLocked));
}

internal sealed record ActivityPoolParticipant(int Id, int? OrganizerAreaId, int? GameActivityId,
    string FirstName, string LastName, string Nickname, DateOnly? BirthDate, List<ParticipantLanguage> ActivityLanguages,
    int DesiredActivities, bool IsActivityLocked, string? CommentNote)
{
    public ParticipantSpotIdentity SpotIdentity => new(Id, OrganizerAreaId, GameActivityId);
    public string DisplayName() => Participant.DisplayName(FirstName, LastName, Nickname);

    public static IQueryable<ActivityPoolParticipant> From(IQueryable<Participant> people, bool mayReadNotes) =>
        people.Select(p => new ActivityPoolParticipant(p.Id, p.OrganizerAreaId, p.GameActivityId, p.FirstName,
            p.LastName, p.Nickname, p.BirthDate, p.ActivityLanguages, p.DesiredActivities,
            p.IsActivityLocked, mayReadNotes ? p.CommentNote : null));
}
