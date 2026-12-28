using System.Data.Common;
using Fastasys.ApiService.Services;
using Fastasys.Modules.Participants.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Participants.Photo;

public record UpdateParticipantPhotoDto(string? Original, string? Cropped);
public sealed record ParticipantPhotoImage(byte[] Bytes, string ContentType);
public enum ParticipantPhotoStatus { Saved, Invalid, NotFound }

public interface IParticipantPhotoOperations
{
    Task<ParticipantPhotoImage?> ReadAsync(int participantId, bool cropped);
    Task<ParticipantPhotoStatus> UpdateAsync(int participantId, UpdateParticipantPhotoDto dto);
    Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct);
}

internal sealed class ParticipantPhotoOperations(ParticipantsDbContext db) : IParticipantPhotoOperations
{
    public Task<ParticipantPhotoImage?> ReadAsync(int participantId, bool cropped) =>
        db.ParticipantPhotos.AsNoTracking().Where(p => p.ParticipantId == participantId)
            .Select(p => cropped ? new ParticipantPhotoImage(p.Cropped, p.CroppedContentType) : new ParticipantPhotoImage(p.Original, p.OriginalContentType))
            .FirstOrDefaultAsync();

    public async Task<ParticipantPhotoStatus> UpdateAsync(int participantId, UpdateParticipantPhotoDto dto)
    {
        var original = ImageFiles.FromDataUrl(dto.Original);
        var cropped = ImageFiles.FromDataUrl(dto.Cropped);
        var originalInfo = original == null ? null : ImageFiles.Inspect(original);
        var croppedInfo = cropped == null ? null : ImageFiles.Inspect(cropped);
        if (originalInfo == null || croppedInfo == null) return ParticipantPhotoStatus.Invalid;
        if (!await db.Set<ParticipantReference>().AnyAsync(p => p.Id == participantId)) return ParticipantPhotoStatus.NotFound;
        var photo = await db.ParticipantPhotos.FindAsync(participantId);
        if (photo == null)
        {
            photo = new ParticipantPhoto { ParticipantId = participantId };
            db.ParticipantPhotos.Add(photo);
        }
        photo.Original = original!;
        photo.OriginalContentType = originalInfo.ContentType;
        photo.Cropped = cropped!;
        photo.CroppedContentType = croppedInfo.ContentType;
        photo.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return ParticipantPhotoStatus.Saved;
    }

    public async Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null) throw new InvalidOperationException("Photo removal requires the shared participant deletion transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<ParticipantsDbContext>(transaction, options => new(options), ct);
        await shared.ParticipantPhotos.Where(row => row.ParticipantId == participantId).ExecuteDeleteAsync(ct);
    }
}
