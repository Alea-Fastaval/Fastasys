using System.Data.Common;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Tickets.Entitlements;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Tests;

// Unit tests intentionally use the shared legacy in-memory graph. Real module enlistment and rollback
// are covered by the PostgreSQL assignment and confirmation tests. The replacement plan is identical.
internal sealed class InMemoryTicketAssignmentWrites(FastasysDbContext db) : ITicketAssignmentWrites, ITicketAssignmentEditor
{
    public async Task ReplaceAsync(int participantId, IReadOnlyCollection<int> wantedTypeIds, CancellationToken ct)
    {
        var current = await db.ParticipantTickets.Where(t => t.ParticipantId == participantId).ToListAsync(ct);
        var currentIds = current.Select(t => t.TicketTypeId).ToHashSet();
        var changed = currentIds.Except(wantedTypeIds).Concat(wantedTypeIds.Except(currentIds)).ToArray();
        if (await db.TicketTypes.AnyAsync(t => changed.Contains(t.Id)
            && (t.Kind == TicketKind.Junior || t.Kind == TicketKind.JuniorReserve), ct))
            throw new JuniorAdmissionChangeException();
        Apply(participantId, current, wantedTypeIds);
        await db.SaveChangesAsync(ct);
    }

    public Task ReplaceReviewedAsync(int participantId, IReadOnlyCollection<int> reviewedTypeIds, IReadOnlyCollection<int> wantedTypeIds, DbTransaction? transaction, CancellationToken ct)
    {
        var reviewed = reviewedTypeIds.ToHashSet();
        var current = db.ParticipantTickets.Local.Where(t => t.ParticipantId == participantId && reviewed.Contains(t.TicketTypeId)).ToList();
        if (current.Count != reviewed.Count) throw new InvalidOperationException("Reviewed ticket rows must be loaded in the caller's scope.");
        Apply(participantId, current, wantedTypeIds);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        db.ParticipantTickets.RemoveRange(db.ParticipantTickets.Where(t => t.ParticipantId == participantId));
        return Task.CompletedTask;
    }

    private void Apply(int participantId, IReadOnlyCollection<ParticipantTicket> current, IReadOnlyCollection<int> wanted)
    {
        var plan = TicketReplacement.Plan(current.Select(t => t.TicketTypeId), wanted);
        db.ParticipantTickets.RemoveRange(current.Where(t => plan.Removed.Contains(t.TicketTypeId)));
        db.ParticipantTickets.AddRange(plan.Added.Select(id => new ParticipantTicket { ParticipantId = participantId, TicketTypeId = id }));
    }

    internal static void Register(IServiceCollection services) => services.AddScoped<ITicketAssignmentWrites, InMemoryTicketAssignmentWrites>()
        .AddScoped<ITicketAssignmentEditor, InMemoryTicketAssignmentWrites>();
}
