using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Modules.Participants.IdCards;

// A template on the previous system "ID skabeloner" page (id-templates). Width and Height are the background's size in pixels.
public record IdCardTemplateDto(int Id, string Name, int Width, int Height, bool HasBackground, IReadOnlyList<IdCardTemplateItemDto> Items);

// An item on a template; DataSource is set for text items only
public record IdCardTemplateItemDto(IdCardItemType Type, int X, int Y, int Width, int Height, int Rotation, IdCardDataSource? DataSource);

public record CreateIdCardTemplateDto(string? Name);

// The previous system's editor saves the whole template after every change: the name and all items
public record UpdateIdCardTemplateDto(string? Name, IReadOnlyList<IdCardTemplateItemDto>? Items);

// A new background as a data URL ("data:image/png;base64,..."), like the previous system's editor sends it
public record IdCardBackgroundDto(string? Image);

// "Kategori-skabeloner": a participant category and its template
public record CategoryIdCardTemplateDto(int CategoryId, string Name, int? TemplateId);

public record UpdateCategoryIdCardTemplateDto(int? TemplateId);
