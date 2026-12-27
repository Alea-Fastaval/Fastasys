using Fastasys.ApiService.Modules.OrganizerAreas.Domain;
using System.ComponentModel.DataAnnotations;
using System.Data;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Fastasys.ApiService.Modules.OrganizerAreas.Directory;

public sealed record OrganizerDirectoryEntry(
    int Id,
    string Name,
    int? AreaId,
    string? Area,
    string? AreaEnglish,
    string? Title,
    int? ReportsToId
);

public sealed record UpdateOrganizerDirectoryEntry([StringLength(120)] string? Title, int? ReportsToId);

[ApiController]
[Route("api/organizer-directory")]
[Authorize(Policy = "ParticipantView")]
public sealed class OrganizerDirectoryController(FastasysDbContext db) : ControllerBase
{
    private IQueryable<Participant> ActiveOrganizers => db.Participants.Where(p => p.Category.IsOrganizer && !p.IsAnnulled);

    [HttpGet]
    public async Task<IReadOnlyList<OrganizerDirectoryEntry>> List(CancellationToken cancellationToken)
    {
        var organizers = await ActiveOrganizers.AsNoTracking()
            .Select(p => new
            {
                p.Id,
                p.FirstName,
                p.LastName,
                p.Nickname,
                p.OrganizerAreaId,
                Area = p.OrganizerArea == null ? null : p.OrganizerArea.NameDanish,
                AreaEnglish = p.OrganizerArea == null ? null : p.OrganizerArea.NameEnglish,
                p.OrganizerTitle,
                p.ReportsToOrganizerId
            })
            .ToListAsync(cancellationToken);
        var ids = organizers.Select(p => p.Id).ToHashSet();
        return organizers.Select(p => new OrganizerDirectoryEntry(
                p.Id,
                Participant.DisplayName(p.FirstName, p.LastName, p.Nickname),
                p.OrganizerAreaId,
                p.Area,
                p.AreaEnglish,
                p.OrganizerTitle,
                p.ReportsToOrganizerId is { } supervisor && ids.Contains(supervisor) ? supervisor : null
            ))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(p => p.Id)
            .ToArray();
    }

    [HttpPut("{id:int}")]
    [Authorize(Policy = "ParticipantManagement")]
    public async Task<IActionResult> Update(int id, UpdateOrganizerDirectoryEntry input, CancellationToken cancellationToken)
    {
        // The entire chain must stay acyclic, including concurrent edits to separate rows.
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            var organizer = await ActiveOrganizers.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (organizer is null) return NotFound();

            if (input.ReportsToId is { } supervisor)
            {
                if (!await ActiveOrganizers.AnyAsync(p => p.Id == supervisor, cancellationToken))
                    return BadRequest(new { code = "unknownOrganizer" });

                // Check hidden and inactive records too: reactivating someone must not introduce a cycle.
                var links = await db.Participants.AsNoTracking()
                    .Where(p => p.ReportsToOrganizerId != null)
                    .ToDictionaryAsync(p => p.Id, p => p.ReportsToOrganizerId, cancellationToken);
                if (ReportingHierarchy.WouldCycle(id, supervisor, links))
                    return BadRequest(new { code = "reportingCycle" });
            }

            var title = input.Title?.Trim();
            organizer.OrganizerTitle = string.IsNullOrEmpty(title) ? null : title;
            organizer.ReportsToOrganizerId = input.ReportsToId;
            await db.SaveChangesAsync(cancellationToken);
            if (tx is not null) await tx.CommitAsync(cancellationToken);
            return NoContent();
        }
        catch (Exception ex) when (
            ex is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure }
                or DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.SerializationFailure } }
                // Npgsql's non-retrying execution strategy wraps transient serialization failures.
                or InvalidOperationException { InnerException: PostgresException { SqlState: PostgresErrorCodes.SerializationFailure } }
                or InvalidOperationException { InnerException: DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.SerializationFailure } } }
        )
        {
            return Conflict(new { code = "directoryChanged" });
        }
    }
}
