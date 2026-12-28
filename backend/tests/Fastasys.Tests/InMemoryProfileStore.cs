using Fastasys.ApiService.Contracts;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Existing fast profile tests execute the same module workflow against their synthetic unit of work.
internal sealed class InMemoryProfileStore(FastasysDbContext db) : IProfileStore
{
    internal static void Register(IServiceCollection services) => services.AddScoped<IProfileStore, InMemoryProfileStore>();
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
