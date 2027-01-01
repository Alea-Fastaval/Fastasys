using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.Activities.Artwork;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Modules.Activities.Programme;

public sealed record ProgrammeArtwork(Guid Version, string AltText);
public sealed record ProgrammeSummary(int Id, ActivityType Type, string TitleDanish, string TitleEnglish,
    string TeaserDanish, string TeaserEnglish, ProgrammeArtwork? Artwork, DateTimeOffset UpdatedAt)
{
    public string? ArtworkPath => Artwork is null ? null : $"/api/programme/v1/activities/{Id}/artwork";
}
public sealed record ProgrammeBlock(DateTime StartsAtUtc, DateTime EndsAtUtc);
public sealed record ProgrammeOccurrence(int Id, DateTime StartsAtUtc, DateTime EndsAtUtc, IReadOnlyList<ProgrammeBlock> AdditionalBlocks);
public sealed record ProgrammeDetail(ProgrammeSummary Summary, string DescriptionDanish, string DescriptionEnglish,
    string Author, decimal DurationHours, int MinPlayersPerTeam, int MaxPlayersPerTeam, int GameMastersPerTeam,
    int? MinAge, ActivityLanguage PlayerLanguage, ActivityLanguage GameMasterLanguage, int Price,
    string ContentWarningsDanish, string ContentWarningsEnglish, IReadOnlyList<ProgrammeOccurrence> Occurrences);
public sealed record ProgrammePublicationStatus(int FestivalYear, DateTimeOffset ActivityUpdatedAt, bool Published, bool HasApproval);
public enum ProgrammePublicationResult { Saved, NotFound, Forbidden, Ineligible, Conflict }

public interface IProgrammePublicationOperations
{
    Task<IReadOnlyList<ProgrammeSummary>> ListAsync(int year, ActivityType? type, int afterId, int limit, CancellationToken ct);
    Task<ProgrammeDetail?> DetailAsync(int year, int id, CancellationToken ct);
    Task<ActivityArtworkFile?> ArtworkAsync(int year, int id, CancellationToken ct);
    Task<ProgrammePublicationStatus?> StatusAsync(int year, int id, CancellationToken ct);
    Task<ProgrammePublicationResult> SetAsync(int year, int id, bool publish, DateTimeOffset expectedActivityUpdatedAt, ActivityType[] permittedTypes, CancellationToken ct);
}

internal sealed class ProgrammePublicationOperations(ActivitiesDbContext db) : IProgrammePublicationOperations
{
    // One predicate for list, detail and image; neither signup visibility nor public artwork grants programme access.
    private IQueryable<Activity> Published(int year) => db.Activities.AsNoTracking().Where(a => !a.IsHidden
        && a.Type != ActivityType.System
        && db.ProgrammePublications.Any(p => p.ActivityId == a.Id && p.FestivalYear == year && p.ActivityUpdatedAt == a.UpdatedAt));

    private IQueryable<ProgrammeSummary> Summaries(IQueryable<Activity> query) =>
        query.Select(a => new ProgrammeSummary(a.Id, a.Type, a.Title, a.TitleEnglish, a.TeaserDanish, a.TeaserEnglish,
            db.ActivityArtworks.Where(image => image.ActivityId == a.Id && image.IsPublic)
                .Select(image => new ProgrammeArtwork(image.Version, image.AltText)).SingleOrDefault(), a.UpdatedAt));

    public async Task<IReadOnlyList<ProgrammeSummary>> ListAsync(int year, ActivityType? type, int afterId, int limit, CancellationToken ct) =>
        await Summaries(Published(year).Where(a => a.Id > afterId && (!type.HasValue || a.Type == type))
            .OrderBy(a => a.Id).Take(limit)).ToListAsync(ct);

    public async Task<ProgrammeDetail?> DetailAsync(int year, int id, CancellationToken ct)
    {
        var query = Published(year).Where(a => a.Id == id);
        var start = ConventionTime.CopenhagenToUtc(new DateTime(year, 1, 1));
        var end = ConventionTime.CopenhagenToUtc(new DateTime(year + 1, 1, 1));
        // A single query, including the publication and the image check; no follow-up query using an unchecked ID.
        return await query.Select(a => new ProgrammeDetail(
            new ProgrammeSummary(a.Id, a.Type, a.Title, a.TitleEnglish, a.TeaserDanish, a.TeaserEnglish,
                db.ActivityArtworks.Where(image => image.ActivityId == a.Id && image.IsPublic)
                    .Select(image => new ProgrammeArtwork(image.Version, image.AltText)).SingleOrDefault(), a.UpdatedAt),
            a.DescriptionDanish, a.DescriptionEnglish, a.Author, a.DurationHours, a.MinPlayersPerTeam, a.MaxPlayersPerTeam,
            a.GameMastersPerTeam, a.MinAge, a.PlayerLanguage, a.GameMasterLanguage, a.Price,
            a.ContentWarningsDanish, a.ContentWarningsEnglish,
            a.Schedules.Where(s => s.CancelledAt == null && s.StartTime >= start && s.EndTime <= end
                    && s.EndTime > s.StartTime
                    && s.AdditionalBlocks.All(b => b.StartTime >= start && b.EndTime <= end && b.EndTime > b.StartTime))
                .OrderBy(s => s.StartTime).ThenBy(s => s.Id)
                .Select(s => new ProgrammeOccurrence(s.Id, s.StartTime, s.EndTime,
                    s.AdditionalBlocks.OrderBy(b => b.StartTime).ThenBy(b => b.Id)
                        .Select(b => new ProgrammeBlock(b.StartTime, b.EndTime)).ToList())).ToList()))
            .SingleOrDefaultAsync(ct);
    }

    public Task<ActivityArtworkFile?> ArtworkAsync(int year, int id, CancellationToken ct) =>
        db.ActivityArtworks.AsNoTracking().Where(image => image.ActivityId == id && image.IsPublic
            && Published(year).Any(a => a.Id == image.ActivityId))
            .Select(image => new ActivityArtworkFile(image.ContentType, image.Bytes)).SingleOrDefaultAsync(ct);

    public Task<ProgrammePublicationStatus?> StatusAsync(int year, int id, CancellationToken ct) =>
        db.Activities.AsNoTracking().Where(a => a.Id == id)
            .Select(a => new ProgrammePublicationStatus(year, a.UpdatedAt, Published(year).Any(p => p.Id == a.Id),
                db.ProgrammePublications.Any(p => p.ActivityId == a.Id && p.FestivalYear == year))).SingleOrDefaultAsync(ct);

    public async Task<ProgrammePublicationResult> SetAsync(int year, int id, bool publish, DateTimeOffset expectedActivityUpdatedAt, ActivityType[] permittedTypes, CancellationToken ct)
    {
        var activity = await db.Activities.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
        if (activity is null) return ProgrammePublicationResult.NotFound;
        if (!permittedTypes.Contains(activity.Type)) return ProgrammePublicationResult.Forbidden;
        if (publish && (activity.IsHidden || activity.Type == ActivityType.System)) return ProgrammePublicationResult.Ineligible;
        if (publish && activity.UpdatedAt != expectedActivityUpdatedAt) return ProgrammePublicationResult.Conflict;
        var row = await db.ProgrammePublications.SingleOrDefaultAsync(p => p.ActivityId == id && p.FestivalYear == year, ct);
        if (!publish)
        {
            if (row is null) return ProgrammePublicationResult.Saved;
            db.ProgrammePublications.Remove(row);
        }
        else
        {
            if (row is not null && row.ActivityUpdatedAt == activity.UpdatedAt) return ProgrammePublicationResult.Saved;
            if (row is null)
            {
                row = new ProgrammePublication { ActivityId = id, FestivalYear = year };
                db.ProgrammePublications.Add(row);
            }
            row.ActivityUpdatedAt = activity.UpdatedAt;
            row.PublishedAt = DateTimeOffset.UtcNow;
        }
        return await db.TrySaveOptimisticAsync(ct, uniqueViolationIsConflict: true)
            ? ProgrammePublicationResult.Saved : ProgrammePublicationResult.Conflict;
    }
}
