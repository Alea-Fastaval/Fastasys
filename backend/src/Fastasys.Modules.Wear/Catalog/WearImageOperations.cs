using Fastasys.Modules.Wear.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Wear.Catalog;

internal sealed class WearImageOperations(WearDbContext db) : IWearImages
{
    public async Task<IReadOnlyList<WearImageDto>> GetAll()
    {
        var images = await db.WearImages.AsNoTracking().Select(i => new WearImageDto(i.Id, i.FileName)).ToListAsync();
        return images.OrderBy(i => i.FileName, StringComparer.Ordinal).ThenBy(i => i.Id).ToList();
    }

    public Task<WearImageFile?> GetFile(int id) => db.WearImages.AsNoTracking().Where(i => i.Id == id)
        .Select(i => new WearImageFile(i.Data, i.ContentType)).FirstOrDefaultAsync();

    public async Task<WearCatalogResult<WearImageDto>> Create(string fileName, string contentType, byte[] data)
    {
        if (await db.WearImages.AnyAsync(i => i.FileName == fileName)) return NameTaken();
        var image = new WearImage { FileName = fileName, ContentType = contentType, Data = data };
        db.WearImages.Add(image);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return NameTaken(); }
        return new(WearCatalogStatus.Ok, new WearImageDto(image.Id, image.FileName));
    }

    private static WearCatalogResult<WearImageDto> NameTaken() => new(WearCatalogStatus.Conflict, Error: new
    {
        message = "There is already an image with that file name",
        reason = "nameTaken",
    });
}
