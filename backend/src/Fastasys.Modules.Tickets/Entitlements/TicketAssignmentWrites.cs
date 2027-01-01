using System.Data.Common;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.Modules.Tickets.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Tickets.Entitlements;

internal sealed class TicketAssignmentWrites : ITicketAssignmentWrites
{
    public async Task ReplaceReviewedAsync(int participantId, IReadOnlyCollection<int> reviewedTypeIds,
        IReadOnlyCollection<int> wantedTypeIds, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null)
            throw new InvalidOperationException("Reviewed ticket writes require the shared signup transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<TicketsDbContext>(transaction, options => new(options), ct);
        var reviewed = reviewedTypeIds.ToHashSet();
        var current = await shared.ParticipantTickets.Where(t => t.ParticipantId == participantId && reviewed.Contains(t.TicketTypeId)).ToListAsync(ct);
        if (current.Count != reviewed.Count) throw new DbUpdateConcurrencyException("Reviewed ticket rows changed before confirmation.");
        Apply(shared, participantId, current, wantedTypeIds);
        await shared.SaveChangesAsync(ct);
    }

    public async Task RemoveAsync(int participantId, DbTransaction? transaction, CancellationToken ct)
    {
        if (transaction is null)
            throw new InvalidOperationException("Ticket removal requires the shared participant deletion transaction.");
        await using var shared = await ModuleDbContexts.EnlistPostgresAsync<TicketsDbContext>(transaction, options => new(options), ct);
        await shared.ParticipantTickets.Where(t => t.ParticipantId == participantId).ExecuteDeleteAsync(ct);
    }

    internal static void Apply(TicketsDbContext context, int participantId, IReadOnlyCollection<TicketSaleReference> current, IReadOnlyCollection<int> wanted)
    {
        var plan = TicketReplacement.Plan(current.Select(t => t.TicketTypeId), wanted);
        context.ParticipantTickets.RemoveRange(current.Where(t => plan.Removed.Contains(t.TicketTypeId)));
        context.ParticipantTickets.AddRange(plan.Added.Select(id => new TicketSaleReference { ParticipantId = participantId, TicketTypeId = id }));
    }
}

internal sealed class TicketAssignmentEditor(TicketsDbContext db) : ITicketAssignmentEditor
{
    public async Task ReplaceAsync(int participantId, IReadOnlyCollection<int> wantedTypeIds, CancellationToken ct)
    {
        var current = await db.ParticipantTickets.Where(t => t.ParticipantId == participantId).ToListAsync(ct);
        var currentIds = current.Select(t => t.TicketTypeId).ToHashSet();
        var changed = currentIds.Except(wantedTypeIds).Concat(wantedTypeIds.Except(currentIds)).ToArray();
        if (await db.TicketTypes.AnyAsync(t => changed.Contains(t.Id)
            && (t.Kind == TicketKind.Junior || t.Kind == TicketKind.JuniorReserve), ct))
            throw new JuniorAdmissionChangeException();
        TicketAssignmentWrites.Apply(db, participantId, current, wantedTypeIds);
        await db.SaveChangesAsync(ct);
    }
}
