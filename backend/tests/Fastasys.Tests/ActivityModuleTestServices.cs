using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Catalog;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

// Direct controller tests exercise the real owner over the same isolated PostgreSQL database.
internal sealed class ActivityModuleTestServices(FastasysDbContext host) : IActivityCatalogOperations, IActivityScheduleWrites
{
    internal static IActivityCatalogOperations Catalog(FastasysDbContext db) => new ActivityModuleTestServices(db);
    internal static IActivityScheduleWrites Schedules(FastasysDbContext db) => new ActivityModuleTestServices(db);

    private ActivitiesDbContext Open() => new(new DbContextOptionsBuilder<ActivitiesDbContext>()
        .UseNpgsql(host.Database.GetConnectionString()).Options);

    private async Task<T> CatalogAsync<T>(Func<IActivityCatalogOperations, Task<T>> action)
    {
        await using var db = Open();
        return await action(new ActivityCatalogOperations(db));
    }

    private async Task<T> SchedulesAsync<T>(Func<IActivityScheduleWrites, Task<T>> action)
    {
        await using var db = Open();
        return await action(new ActivityScheduleOperations(db));
    }

    private async Task SchedulesAsync(Func<IActivityScheduleWrites, Task> action)
    {
        await using var db = Open();
        await action(new ActivityScheduleOperations(db));
    }

    public Task<IReadOnlyList<ActivitySummaryDto>> ListAsync(ActivityType[]? types = null) => CatalogAsync(s => s.ListAsync(types));
    public Task<ActivityDto?> GetAsync(int id, bool mayManageTeams, int? programmeYear = null) => CatalogAsync(s => s.GetAsync(id, mayManageTeams, programmeYear));
    public Task<ActivityCatalogResult> CreateAsync(CreateActivityDto dto, bool mayManageTeams, int? programmeYear = null) => CatalogAsync(s => s.CreateAsync(dto, mayManageTeams, programmeYear));
    public Task<ActivityCatalogResult> UpdateAsync(int id, UpdateActivityDto dto, bool mayManageTeams, int? programmeYear = null) => CatalogAsync(s => s.UpdateAsync(id, dto, mayManageTeams, programmeYear));
    public Task<ActivityCatalogResult> UpdateKarmaAsync(int id, UpdateActivityKarmaDto dto) => CatalogAsync(s => s.UpdateKarmaAsync(id, dto));
    Task<ActivityCatalogResult> IActivityCatalogOperations.DeleteAsync(int id) => CatalogAsync(s => s.DeleteAsync(id));

    public Task<int> CreateAsync(int activityId, ScheduleDraft draft, CancellationToken ct = default) => SchedulesAsync(s => s.CreateAsync(activityId, draft, ct));
    public Task UpdateAsync(int id, ScheduleDraft draft, ScheduleBlockDraft[]? blocks, DbTransaction? transaction, CancellationToken ct = default) => SchedulesAsync(s => s.UpdateAsync(id, draft, blocks, transaction, ct));
    public Task SetCancellationAsync(int id, bool cancelled, DbTransaction? transaction, CancellationToken ct = default) => SchedulesAsync(s => s.SetCancellationAsync(id, cancelled, transaction, ct));
    public Task DeleteAsync(int id, CancellationToken ct = default) => SchedulesAsync(s => s.DeleteAsync(id, ct));
}
