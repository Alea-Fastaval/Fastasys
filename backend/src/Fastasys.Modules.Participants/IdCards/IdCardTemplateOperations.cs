using System.Linq.Expressions;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Modules.Participants.Persistence;
using Microsoft.EntityFrameworkCore;
using IdCardTemplate = Fastasys.Modules.Participants.Persistence.IdCardTemplate;
using IdCardTemplateItem = Fastasys.Modules.Participants.Persistence.IdCardTemplateItem;

namespace Fastasys.ApiService.Modules.Participants.IdCards;

public enum IdCardTemplateStatus { Saved, NotFound, Invalid }
public sealed record IdCardTemplateResult(IdCardTemplateStatus Status, IdCardTemplateDto? Template = null, string? Message = null);
public sealed record IdCardImage(byte[] Bytes, string ContentType);

public interface IIdCardTemplateOperations
{
    Task<IReadOnlyList<IdCardTemplateDto>> ListAsync();
    Task<IdCardTemplateDto?> GetAsync(int id);
    Task<IdCardImage?> BackgroundAsync(int id);
    Task<IdCardTemplateResult> CreateAsync(CreateIdCardTemplateDto dto);
    Task<IdCardTemplateResult> UpdateAsync(int id, UpdateIdCardTemplateDto dto);
    Task<IdCardTemplateResult> UpdateBackgroundAsync(int id, IdCardBackgroundDto dto);
    Task<IdCardTemplateResult> CopyAsync(int id);
    Task<bool> DeleteAsync(int id);
    Task<IReadOnlyList<CategoryIdCardTemplateDto>> CategoriesAsync();
    Task<IdCardTemplateResult> UpdateCategoryAsync(int categoryId, UpdateCategoryIdCardTemplateDto dto);
}

internal sealed class IdCardTemplateOperations(ParticipantsDbContext db) : IIdCardTemplateOperations
{
    private const int MaxNameLength = 128;

    public async Task<IReadOnlyList<IdCardTemplateDto>> ListAsync() => await Templates(_ => true).ToListAsync();
    public Task<IdCardTemplateDto?> GetAsync(int id) => Templates(t => t.Id == id).FirstOrDefaultAsync();
    public Task<IdCardImage?> BackgroundAsync(int id) => db.IdCardTemplates.AsNoTracking()
        .Where(t => t.Id == id && t.Background != null)
        .Select(t => new IdCardImage(t.Background!, t.BackgroundContentType!)).FirstOrDefaultAsync();

    public async Task<IdCardTemplateResult> CreateAsync(CreateIdCardTemplateDto dto)
    {
        var name = dto.Name?.Trim();
        if (string.IsNullOrEmpty(name)) return new(IdCardTemplateStatus.Invalid, Message: "The template needs a name");
        if (name.Length > MaxNameLength) return new(IdCardTemplateStatus.Invalid, Message: "The name is too long");
        var template = new IdCardTemplate { Name = name };
        db.IdCardTemplates.Add(template);
        await db.SaveChangesAsync();
        return new(IdCardTemplateStatus.Saved, ToDto(template));
    }

    public async Task<IdCardTemplateResult> UpdateAsync(int id, UpdateIdCardTemplateDto dto)
    {
        var (isValid, error) = ValidateUpdate(dto);
        if (!isValid) return new(IdCardTemplateStatus.Invalid, Message: error);
        var template = await db.IdCardTemplates.Include(t => t.Items).FirstOrDefaultAsync(t => t.Id == id);
        if (template == null) return Missing();
        template.Name = dto.Name!;
        db.IdCardTemplateItems.RemoveRange(template.Items);
        template.Items = dto.Items!.Select(i => new IdCardTemplateItem
        {
            Type = i.Type,
            X = i.X,
            Y = i.Y,
            Width = i.Width,
            Height = i.Height,
            Rotation = i.Rotation,
            DataSource = i.Type == IdCardItemType.Text ? i.DataSource : null,
        }).ToList();
        await db.SaveChangesAsync();
        return new(IdCardTemplateStatus.Saved, ToDto(template));
    }

    public async Task<IdCardTemplateResult> UpdateBackgroundAsync(int id, IdCardBackgroundDto dto)
    {
        var bytes = ImageFiles.FromDataUrl(dto.Image);
        var image = bytes == null ? null : ImageFiles.Inspect(bytes);
        if (image == null) return new(IdCardTemplateStatus.Invalid, Message: "The background must be a PNG, JPEG or GIF image of at most 10 MB");
        var template = await db.IdCardTemplates.Include(t => t.Items).FirstOrDefaultAsync(t => t.Id == id);
        if (template == null) return Missing();
        template.Background = bytes;
        template.BackgroundContentType = image.ContentType;
        template.Width = image.Width;
        template.Height = image.Height;
        await db.SaveChangesAsync();
        return new(IdCardTemplateStatus.Saved, ToDto(template));
    }

    public async Task<IdCardTemplateResult> CopyAsync(int id)
    {
        var original = await db.IdCardTemplates.AsNoTracking().Include(t => t.Items).FirstOrDefaultAsync(t => t.Id == id);
        if (original == null) return Missing();
        var name = "Copy of " + original.Name;
        var copy = new IdCardTemplate
        {
            Name = name.Length > MaxNameLength ? name[..MaxNameLength] : name,
            Background = original.Background,
            BackgroundContentType = original.BackgroundContentType,
            Width = original.Width,
            Height = original.Height,
            Items = original.Items.OrderBy(i => i.Id).Select(i => new IdCardTemplateItem
            {
                Type = i.Type,
                X = i.X,
                Y = i.Y,
                Width = i.Width,
                Height = i.Height,
                Rotation = i.Rotation,
                DataSource = i.DataSource,
            }).ToList(),
        };
        db.IdCardTemplates.Add(copy);
        await db.SaveChangesAsync();
        return new(IdCardTemplateStatus.Saved, ToDto(copy));
    }

    public async Task<bool> DeleteAsync(int id)
    {
        var template = await db.IdCardTemplates.FindAsync(id);
        if (template == null) return false;
        // The existing database SET NULL constraints clear participant/category template links atomically.
        db.IdCardTemplates.Remove(template);
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<IReadOnlyList<CategoryIdCardTemplateDto>> CategoriesAsync() => await db.ParticipantCategories.AsNoTracking()
        .OrderBy(c => c.Id).Select(c => new CategoryIdCardTemplateDto(c.Id, c.Name, c.IdCardTemplateId)).ToListAsync();

    public async Task<IdCardTemplateResult> UpdateCategoryAsync(int categoryId, UpdateCategoryIdCardTemplateDto dto)
    {
        var category = await db.ParticipantCategories.FindAsync(categoryId);
        if (category == null) return new(IdCardTemplateStatus.NotFound, Message: "Category not found");
        var templateId = dto.TemplateId is null or 0 ? null : dto.TemplateId;
        if (templateId != null && !await db.IdCardTemplates.AnyAsync(t => t.Id == templateId))
            return new(IdCardTemplateStatus.Invalid, Message: "Unknown template");
        category.IdCardTemplateId = templateId;
        await db.SaveChangesAsync();
        return new(IdCardTemplateStatus.Saved);
    }

    private static IdCardTemplateResult Missing() => new(IdCardTemplateStatus.NotFound, Message: "Template not found");

    private IQueryable<IdCardTemplateDto> Templates(Expression<Func<IdCardTemplate, bool>> filter) =>
        db.IdCardTemplates
            .AsNoTracking()
            .Where(filter)
            .OrderBy(t => t.Id)
            .Select(t => new IdCardTemplateDto(
                t.Id,
                t.Name,
                t.Width,
                t.Height,
                t.Background != null,
                t.Items
                    .OrderBy(i => i.Id)
                    .Select(i => new IdCardTemplateItemDto(i.Type, i.X, i.Y, i.Width, i.Height, i.Rotation, i.DataSource))
                    .ToList()));

    private static IdCardTemplateDto ToDto(IdCardTemplate t) =>
        new(
            t.Id,
            t.Name,
            t.Width,
            t.Height,
            t.Background != null,
            t.Items.Select(i => new IdCardTemplateItemDto(i.Type, i.X, i.Y, i.Width, i.Height, i.Rotation, i.DataSource)).ToList());

    // The previous system stores positions and sizes as unsigned numbers; the editor keeps the rotation within 0-359 and gives a
    // text item a data source
    private static (bool IsValid, string Error) ValidateUpdate(UpdateIdCardTemplateDto dto)
    {
        if (dto.Name == null) return (false, "The template needs a name");
        if (dto.Name.Length > MaxNameLength) return (false, "The name is too long");
        if (dto.Items == null) return (false, "The template's items are missing");

        foreach (var item in dto.Items)
        {
            if (!Enum.IsDefined(item.Type)) return (false, "Unknown item type");
            if (item.X < 0 || item.Y < 0 || item.Width < 0 || item.Height < 0) return (false, "Positions and sizes can't be negative");
            if (item.Rotation is < 0 or > 359) return (false, "The rotation must be 0-359 degrees");
            if (item.Type == IdCardItemType.Text && (item.DataSource == null || !Enum.IsDefined(item.DataSource.Value)))
            {
                return (false, "A text item needs a data source");
            }
        }

        return (true, string.Empty);
    }

}
