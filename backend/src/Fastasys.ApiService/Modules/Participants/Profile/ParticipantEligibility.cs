using Fastasys.ApiService.Services;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Profile;

internal sealed class ParticipantEligibility(FastasysDbContext db) : IParticipantEligibility, IParticipantLodgingFacts, Fastasys.Modules.Boardgames.Contracts.IBoardgameBorrowers
{
    public async Task<ParticipantHandoutFact?> ReadHandoutIdentityAsync(int participantId, CancellationToken ct)
    {
        var person = await db.Participants.AsNoTracking().Include(p => p.Category).FirstOrDefaultAsync(p => p.Id == participantId, ct);
        return person is null ? null : new(person.Id, person.DisplayName(), person.Category.Name, person.IsAnnulled, person.CheckedInAt != null);
    }

    public async Task<IReadOnlyList<ParticipantIdentityMatch>> SearchIdentityAsync(string term, CancellationToken ct)
    {
        if (int.TryParse(term, out var participantId))
        {
            var match = await db.Participants.AsNoTracking().Where(p => p.Id == participantId)
                .Select(p => new { p.Id, p.FirstName, p.LastName, p.Nickname }).SingleOrDefaultAsync(ct);
            return match is null ? [] : [new(match.Id, Participant.DisplayName(match.FirstName, match.LastName, match.Nickname))];
        }

        if (term.Length < 2)
            return [];

        var search = term.ToLowerInvariant();
        var matches = await db.Participants.AsNoTracking()
            .Where(p => (p.FirstName + " " + p.LastName).ToLower().Contains(search) || p.Nickname.ToLower().Contains(search))
            .OrderBy(p => p.FirstName).ThenBy(p => p.LastName).ThenBy(p => p.Id).Take(20)
            .Select(p => new { p.Id, p.FirstName, p.LastName, p.Nickname }).ToListAsync(ct);
        return matches.Select(p => new ParticipantIdentityMatch(p.Id, Participant.DisplayName(p.FirstName, p.LastName, p.Nickname))).ToList();
    }

    public Task<bool> ExistsAsync(int participantId, CancellationToken ct) =>
        db.Participants.AnyAsync(p => p.Id == participantId, ct);

    public async Task<ActiveParticipantFact?> ReadActiveIdentityAsync(int participantId, CancellationToken ct)
    {
        var person = await db.Participants.AsNoTracking().SingleOrDefaultAsync(p => p.Id == participantId && !p.IsAnnulled, ct);
        return person is null ? null : new(person.Id, person.DisplayName());
    }

    public async Task<IReadOnlyList<ActiveParticipantFact>> ReadActiveIdentitiesAsync(int[] participantIds, CancellationToken ct)
    {
        var people = await db.Participants.AsNoTracking().Where(p => participantIds.Contains(p.Id) && !p.IsAnnulled)
            .Select(p => new { p.Id, p.FirstName, p.LastName, p.Nickname }).ToArrayAsync(ct);
        return people.Select(p => new ActiveParticipantFact(p.Id, Participant.DisplayName(p.FirstName, p.LastName, p.Nickname)))
            .OrderBy(p => p.Name).ThenBy(p => p.Id).ToArray();
    }

    public Task<bool> IsActiveAsync(int participantId, CancellationToken ct) =>
        db.Participants.AnyAsync(p => p.Id == participantId && !p.IsAnnulled, ct);

    public Task<int> CountAllAsync(CancellationToken ct) => db.Participants.CountAsync(ct);

    public Task<int> CountActiveAsync(IReadOnlyCollection<int> participantIds, CancellationToken ct) =>
        db.Participants.CountAsync(p => participantIds.Contains(p.Id) && !p.IsAnnulled, ct);
    public async Task<IReadOnlyList<ParticipantLodgingFact>> ReadPlanningPeopleAsync(int[] participantIds, int[] assignedParticipantIds, DateOnly firstNight, CancellationToken ct)
    {
        var people = await db.Participants.AsNoTracking().Where(person => participantIds.Contains(person.Id) && (!person.IsAnnulled || assignedParticipantIds.Contains(person.Id)))
            .Select(person => new
            {
                person.Id,
                person.FirstName,
                person.LastName,
                person.Nickname,
                person.BirthDate,
                person.SleepingNote,
                person.CommentNote,
                person.SleepingAreas,
                person.IsAnnulled,
            }).ToArrayAsync(ct);
        return people.Select(person => new ParticipantLodgingFact(person.Id,
            Participant.DisplayName(person.FirstName, person.LastName, person.Nickname),
            ParticipantRules.AgeOn(person.BirthDate, firstNight), person.SleepingNote, person.CommentNote,
            person.SleepingAreas.Select(SleepingAreaValues.KeyOf).Distinct().ToArray(), person.IsAnnulled)).ToArray();
    }
}
