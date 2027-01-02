using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.Activities.Artwork;

public enum ActivityArtworkStatus { Saved, Invalid, NotFound, Conflict }
public sealed record ActivityArtworkResult(ActivityArtworkStatus Status, string? Error = null, ActivityArtworkDto? Value = null);
public sealed record ActivityArtworkFile(string ContentType, byte[] Bytes);

public interface IActivityArtworkOperations
{
    Task<ActivityArtworkDto?> Metadata(int id, bool publicOnly, CancellationToken ct);
    Task<ActivityArtworkFile?> Content(int id, bool publicOnly, CancellationToken ct);
    Task<ActivityArtworkResult> Replace(int id, string description, bool isPublic, Func<Task<ActivityArtworkImage?>> readImage, CancellationToken ct, int? programmeYear = null);
    Task<bool> Delete(int id, CancellationToken ct);
}

internal sealed class ActivityArtworkOperations(ActivitiesDbContext db) : IActivityArtworkOperations
{
    // Re-check the actual activity visibility on every public request.
    private IQueryable<ActivityArtwork> Read(int id, bool publicOnly) => db.ActivityArtworks.AsNoTracking().Where(row =>
        row.ActivityId == id && (!publicOnly || row.IsPublic && !row.Activity.IsHidden && row.Activity.Type != ActivityType.System));

    public Task<ActivityArtworkDto?> Metadata(int id, bool publicOnly, CancellationToken ct) =>
        Read(id, publicOnly).Select(row => new ActivityArtworkDto(row.AltText, row.IsPublic, row.Version, row.ContentType, row.Width, row.Height)).SingleOrDefaultAsync(ct);

    public Task<ActivityArtworkFile?> Content(int id, bool publicOnly, CancellationToken ct) =>
        Read(id, publicOnly).Select(row => new ActivityArtworkFile(row.ContentType, row.Bytes)).SingleOrDefaultAsync(ct);

    public async Task<ActivityArtworkResult> Replace(int id, string description, bool isPublic, Func<Task<ActivityArtworkImage?>> readImage, CancellationToken ct, int? programmeYear = null)
    {
        var activity = await db.Activities.Where(row => row.Id == id)
            .Select(row => new { row.IsHidden, row.Type }).SingleOrDefaultAsync(ct);
        if (activity is null)
            return new(ActivityArtworkStatus.NotFound);
        if (isPublic && (activity.Type == ActivityType.System || activity.IsHidden && (programmeYear is null ||
                !await db.ProgrammePublications.AnyAsync(row => row.ActivityId == id && row.FestivalYear == programmeYear, ct))))
            return new(ActivityArtworkStatus.Conflict, "activity_artwork_not_public");

        var image = await readImage();
        if (image is null) return new(ActivityArtworkStatus.Invalid, "invalid_activity_artwork");

        // Load and replace the old record only after the new upload has passed validation.
        var artwork = await db.ActivityArtworks.SingleOrDefaultAsync(row => row.ActivityId == id, ct);
        if (artwork is null)
        {
            artwork = new ActivityArtwork { ActivityId = id };
            db.ActivityArtworks.Add(artwork);
        }

        artwork.AltText = description;
        artwork.IsPublic = isPublic;
        artwork.Version = Guid.NewGuid();
        artwork.ContentType = image.ContentType;
        artwork.Width = image.Width;
        artwork.Height = image.Height;
        artwork.Bytes = image.Bytes;
        try
        {
            if (!await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true))
                return new(ActivityArtworkStatus.Conflict, "activity_artwork_changed");
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            return new(ActivityArtworkStatus.NotFound);
        }

        return new(ActivityArtworkStatus.Saved, Value: ToDto(artwork));
    }

    public async Task<bool> Delete(int id, CancellationToken ct)
    {
        var artwork = await db.ActivityArtworks.SingleOrDefaultAsync(row => row.ActivityId == id, ct);
        if (artwork is null)
            return true;
        db.ActivityArtworks.Remove(artwork);
        if (!await db.TrySaveOptimisticAsync(ct))
            return false;

        return true;
    }

    private static ActivityArtworkDto ToDto(ActivityArtwork row) => new(row.AltText, row.IsPublic, row.Version, row.ContentType, row.Width, row.Height);
}
