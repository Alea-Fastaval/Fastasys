using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Profile;

// Owner-neutral scalar view. The actual persistence implementation remains internal.
public interface IProfileStore
{
    ParticipantProfileData New();
    Task<ParticipantProfileData?> FindAsync(int id);
    Task<List<int>> UsedIdsAsync();
    void Add(ParticipantProfileData participant);
    void Detach(ParticipantProfileData participant);
    Task SaveAsync();
    Task<bool> TrySaveAsync();
    Task<bool> CategoryExistsAsync(int id);
    Task<bool> CountryExistsAsync(string code);
    Task<bool> TemplateExistsAsync(int id);
}

public interface IProfileValidationFacts
{
    Task<bool> HasAuditedPaymentsAsync(int participantId);
    Task<bool> IsActiveOrganizerAreaAsync(int organizerAreaId);
    Task<bool> IsKnownGameAsync(int activityId);
}

internal sealed class ProfileStore(ParticipantsDbContext db) : IProfileStore
{
    public ParticipantProfileData New() => new Participant();
    public async Task<ParticipantProfileData?> FindAsync(int id) => await db.Participants.FindAsync(id);
    public Task<List<int>> UsedIdsAsync() => db.Participants.Select(p => p.Id).ToListAsync();
    public void Add(ParticipantProfileData participant) => db.Participants.Add((Participant)participant);
    public void Detach(ParticipantProfileData participant) => db.Entry(participant).State = EntityState.Detached;
    public async Task SaveAsync() => await db.SaveChangesAsync();
    public Task<bool> TrySaveAsync() => db.TrySaveOptimisticAsync(default);
    public Task<bool> CategoryExistsAsync(int id) => db.ParticipantCategories.AnyAsync(row => row.Id == id);
    public Task<bool> CountryExistsAsync(string code) => db.Countries.AnyAsync(row => row.Code == code);
    public Task<bool> TemplateExistsAsync(int id) => db.IdCardTemplates.AnyAsync(row => row.Id == id);
}
