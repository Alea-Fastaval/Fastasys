using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.IdCards;
using Fastasys.ApiService.Modules.Participants.Photo;
using Fastasys.Modules.Participants.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Direct controller operations use the owned PostgreSQL context. The synthetic lifecycle
// fixture stages photo removal against its in-memory participant unit of work.
internal sealed class ParticipantDocumentTestServices(FastasysDbContext host) : IIdCardTemplateOperations, IParticipantPhotoOperations
{
    internal static void Register(IServiceCollection services) => services.AddScoped<IParticipantPhotoOperations, ParticipantDocumentTestServices>();

    private ParticipantsDbContext Open() => new(new DbContextOptionsBuilder<ParticipantsDbContext>()
        .UseNpgsql(host.Database.GetConnectionString()).Options);

    private async Task<T> Template<T>(Func<IdCardTemplateOperations, Task<T>> action)
    {
        await using var db = Open();
        return await action(new IdCardTemplateOperations(db));
    }

    private async Task<T> Photo<T>(Func<ParticipantPhotoOperations, Task<T>> action)
    {
        await using var db = Open();
        return await action(new ParticipantPhotoOperations(db));
    }

    public Task<IReadOnlyList<IdCardTemplateDto>> ListAsync() => Template(op => op.ListAsync());
    public Task<IdCardTemplateDto?> GetAsync(int id) => Template(op => op.GetAsync(id));
    public Task<IdCardImage?> BackgroundAsync(int id) => Template(op => op.BackgroundAsync(id));
    public Task<IdCardTemplateResult> CreateAsync(CreateIdCardTemplateDto dto) => Template(op => op.CreateAsync(dto));
    public Task<IdCardTemplateResult> UpdateAsync(int id, UpdateIdCardTemplateDto dto) => Template(op => op.UpdateAsync(id, dto));
    public Task<IdCardTemplateResult> UpdateBackgroundAsync(int id, IdCardBackgroundDto dto) => Template(op => op.UpdateBackgroundAsync(id, dto));
    public Task<IdCardTemplateResult> CopyAsync(int id) => Template(op => op.CopyAsync(id));
    public Task<bool> DeleteAsync(int id) => Template(op => op.DeleteAsync(id));
    public Task<IReadOnlyList<CategoryIdCardTemplateDto>> CategoriesAsync() => Template(op => op.CategoriesAsync());
    public Task<IdCardTemplateResult> UpdateCategoryAsync(int categoryId, UpdateCategoryIdCardTemplateDto dto) => Template(op => op.UpdateCategoryAsync(categoryId, dto));

    public Task<ParticipantPhotoImage?> ReadAsync(int participantId, bool cropped) => Photo(op => op.ReadAsync(participantId, cropped));
    public Task<ParticipantPhotoStatus> UpdateAsync(int participantId, UpdateParticipantPhotoDto dto) => Photo(op => op.UpdateAsync(participantId, dto));
    public async Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (!host.Database.IsRelational())
        {
            host.ParticipantPhotos.RemoveRange(host.ParticipantPhotos.Where(row => row.ParticipantId == participantId));
            return;
        }
        await using var owner = Open();
        await new ParticipantPhotoOperations(owner).RemoveAsync(participantId, transaction, ct);
    }
}
