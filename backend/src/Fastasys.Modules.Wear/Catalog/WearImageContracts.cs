namespace Fastasys.ApiService.Modules.Wear.Catalog;

// An uploaded image in the edit form's "Tilføj billede" list
public record WearImageDto(int Id, string FileName);

// "Upload billede til wear": the chosen file's name and the file as a data URL ("data:image/png;base64,...")
public record CreateWearImageDto(string? FileName, string? Data);

public record WearImageFile(byte[] Data, string ContentType);

public interface IWearImages
{
    Task<IReadOnlyList<WearImageDto>> GetAll();
    Task<WearImageFile?> GetFile(int id);
    Task<WearCatalogResult<WearImageDto>> Create(string fileName, string contentType, byte[] data);
}
