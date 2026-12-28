using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Modules.Tickets.Catalog;

internal sealed class TicketCatalog(FastasysDbContext db) : ITicketCatalog, IParticipantTicketFacts, ITicketLodgingFacts
{
    public async Task<IReadOnlyList<TicketOption>> ReadOfferedAsync(CancellationToken ct) => await db.TicketTypes.AsNoTracking()
        .Where(type => type.IsOfferedInSignup).OrderBy(type => type.Id)
        .Select(type => new TicketOption(type.Id, type.Price, type.Day, type.Kind, type.IsAllConvention,
            type.AgeGroup, type.IsForAleaMembers, type.IsForOrganizers, type.IsFastaFamily, true, ""))
        .ToListAsync(ct);

    public async Task<int?> ReadOfferedBankFeeAsync(CancellationToken ct)
    {
        var prices = await db.TicketTypes.AsNoTracking().Where(type => type.Kind == TicketKind.BankFee && type.IsOfferedInSignup)
            .Select(type => type.Price).Take(2).ToListAsync(ct);
        return prices.Count == 1 ? prices[0] : null;
    }

    public Task<int> CountActiveBusTicketsAsync(CancellationToken ct) => db.ParticipantTickets.CountAsync(
        ticket => ticket.TicketType.Kind == TicketKind.Bus && !ticket.Participant.IsAnnulled, ct);

    public async Task<IReadOnlyList<TicketPriceFact>> ReadPricesAsync(int participantId, CancellationToken ct) =>
        await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == participantId)
            .Select(t => new TicketPriceFact(t.TicketType.Kind, t.TicketType.Price, t.TicketType.Name)).ToListAsync(ct);

    public async Task<IReadOnlyList<TicketAccountingFact>> ReadAccountingAsync(CancellationToken ct) =>
        await db.ParticipantTickets.AsNoTracking().Where(t => !t.Participant.IsAnnulled)
            .GroupBy(t => new { t.TicketType.Kind, t.TicketType.Name, t.TicketType.Price })
            .Select(g => new TicketAccountingFact(g.Key.Kind, g.Key.Name, g.Count(), (decimal)g.Key.Price * g.Count())).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<int, decimal>> ReadActiveChargesAsync(CancellationToken ct) =>
        await db.ParticipantTickets.AsNoTracking().Where(t => !t.Participant.IsAnnulled)
            .GroupBy(t => t.ParticipantId).Select(g => new { Id = g.Key, Amount = g.Sum(t => (decimal)t.TicketType.Price) })
            .ToDictionaryAsync(g => g.Id, g => g.Amount, ct);

    public Task<int[]> ReadAttendingAsync(DateOnly day, DateOnly? firstDay, DateOnly? lastDay, CancellationToken ct, int? participantId = null)
    {
        var allConvention = firstDay is { } first && lastDay is { } last && day >= first && day <= last;
        return db.ParticipantTickets.AsNoTracking().Where(row =>
            (participantId == null || row.ParticipantId == participantId)
            && (row.TicketType.Kind == TicketKind.Entrance || row.TicketType.Kind == TicketKind.Junior || row.TicketType.Kind == TicketKind.Parent)
            && (row.TicketType.IsAllConvention ? allConvention && row.TicketType.Day >= firstDay && row.TicketType.Day <= lastDay : row.TicketType.Day == day))
            .Select(row => row.ParticipantId).Distinct().ToArrayAsync(ct);
    }

    public Task<bool> SleepsOnPremisesAsync(int participantId, CancellationToken ct) => db.ParticipantTickets.AnyAsync(
        t => t.ParticipantId == participantId && t.TicketType.Kind == TicketKind.Sleeping, ct);

    public Task<bool> HasLastNightTicketAsync(DateOnly day, CancellationToken ct) => db.TicketTypes.AsNoTracking().AnyAsync(ticket =>
        ticket.Kind == TicketKind.Sleeping && !ticket.IsAllConvention && ticket.Day == day
        && (ticket.IsOfferedInSignup || db.ParticipantTickets.Any(purchase => purchase.TicketTypeId == ticket.Id)), ct);

    public async Task<IReadOnlyList<SleepingTicketFact>> ReadSleepingTicketsAsync(DateOnly start, DateOnly checkout,
        DateOnly lastNight, int? participantId, CancellationToken ct) => await db.ParticipantTickets.AsNoTracking()
            .Where(row => (participantId == null || row.ParticipantId == participantId)
                && row.TicketType.Kind == TicketKind.Sleeping
                && (row.TicketType.IsAllConvention
                    ? row.TicketType.Day >= start && row.TicketType.Day <= checkout
                    : row.TicketType.Day >= start && row.TicketType.Day <= lastNight))
            .Select(row => new SleepingTicketFact(row.ParticipantId, row.TicketType.Day, row.TicketType.IsAllConvention))
            .ToListAsync(ct);
}
