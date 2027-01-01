using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Signup.Evaluation;

internal static class JuniorCapacityFacts
{
    // Equal to the existing signup confirmation lock. Every admission decision re-reads capacity under it.
    public static Task LockAsync(FastasysDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({1179866192}, {3})", ct);

    public static async Task<JuniorCapacity> ReadAsync(FastasysDbContext db, CancellationToken ct)
    {
        var active = await db.Participants.AsNoTracking()
            .Where(p => p.CategoryId == ParticipantCategory.JuniorId && !p.IsAnnulled)
            .Select(p => new
            {
                Reserve = p.Tickets.Count(t => t.TicketType.Kind == TicketKind.JuniorReserve),
                Accepted = p.Tickets.Count(t => t.TicketType.Kind == TicketKind.Junior),
            }).ToListAsync(ct);
        // Missing/contradictory historic tickets cannot free capacity accidentally.
        return new(active.Count, active.Count(p => p.Reserve == 1 && p.Accepted == 0));
    }
}
