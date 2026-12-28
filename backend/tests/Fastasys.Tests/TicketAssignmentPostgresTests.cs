using Fastasys.Modules.Tickets.Persistence;
using Fastasys.ApiService.Modules.Tickets.Entitlements;
using Microsoft.EntityFrameworkCore.Storage;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class TicketAssignmentPostgresTests
{
    [PostgresFact]
    public async Task StagedReplacementAndRemovalRespectCallerTransactionAndReadFacts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        int participantId, historicId, sleepingId;
        var day = new DateOnly(2027, 3, 24);
        await using (var setup = new FastasysDbContext(database.Options))
        {
            var participant = new Participant { FirstName = "Synthetic" };
            var historical = new TicketType { Name = "Staff-only historical", Kind = TicketKind.Entrance, IsAllConvention = true, Price = 300, Day = day, IsOfferedInSignup = false };
            var sleeping = new TicketType { Name = "Sleeping", Kind = TicketKind.Sleeping, Price = 50, Day = day };
            setup.Add(new ParticipantTicket { Participant = participant, TicketType = historical });
            setup.Add(sleeping);
            await setup.SaveChangesAsync(ct);
            (participantId, historicId, sleepingId) = (participant.Id, historical.Id, sleeping.Id);
        }
        await using (var rejected = new FastasysDbContext(database.Options))
        {
            var writes = ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(rejected);
            await using var transaction = await rejected.Database.BeginTransactionAsync(ct);
            await writes.ReplaceReviewedAsync(participantId, [historicId], [sleepingId], transaction.GetDbTransaction(), ct);
            Assert.Equal(sleepingId, await rejected.ParticipantTickets.AsNoTracking().Where(row => row.ParticipantId == participantId)
                .Select(row => row.TicketTypeId).SingleAsync(ct));
            await rejected.SaveChangesAsync(ct);
            await transaction.RollbackAsync(ct);
        }
        await using (var confirmed = new FastasysDbContext(database.Options))
        {
            var facts = ParticipantModuleTestServices.Resolve<IParticipantTicketFacts>(confirmed);
            Assert.False(await facts.SleepsOnPremisesAsync(participantId, ct));
            Assert.Equal(300, TicketPriceRules.Entry(await facts.ReadPricesAsync(participantId, ct)));
            var catalog = ParticipantModuleTestServices.Resolve<ITicketCatalog>(confirmed);
            Assert.DoesNotContain(await catalog.ReadOfferedAsync(ct), t => t.Id == historicId);
            var writes = ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(confirmed);
            // Confirmation already holds the reviewed ticket row in its scoped change tracker.
            _ = await confirmed.ParticipantTickets.Where(t => t.ParticipantId == participantId).ToListAsync(ct);
            await using var transaction = await confirmed.Database.BeginTransactionAsync(ct);
            await writes.ReplaceReviewedAsync(participantId, [historicId], [historicId, sleepingId, sleepingId], transaction.GetDbTransaction(), ct);
            await confirmed.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            Assert.True(await facts.SleepsOnPremisesAsync(participantId, ct));
            Assert.Equal(350, TicketPriceRules.Entry(await facts.ReadPricesAsync(participantId, ct)));
        }
        await using (var removal = new FastasysDbContext(database.Options))
        {
            await using var transaction = await removal.Database.BeginTransactionAsync(ct);
            var writes = ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(removal);
            await writes.RemoveAsync(participantId, transaction.GetDbTransaction(), ct);
            await removal.SaveChangesAsync(ct);
            await transaction.RollbackAsync(ct);
        }
        await using var verification = new FastasysDbContext(database.Options);
        Assert.Equal(2, await verification.ParticipantTickets.CountAsync(t => t.ParticipantId == participantId, ct));

        // A staff-added, unreviewed row is not silently removed by a later confirmation.
        var extra = new TicketType { Name = "Extra staff ticket", Kind = TicketKind.Other, Day = day, IsOfferedInSignup = false };
        verification.ParticipantTickets.Add(new ParticipantTicket { ParticipantId = participantId, TicketType = extra });
        await verification.SaveChangesAsync(ct);
        await using var review = await verification.Database.BeginTransactionAsync(ct);
        var reviewedWrites = ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(verification);
        await reviewedWrites.ReplaceReviewedAsync(participantId, [historicId, sleepingId], [sleepingId], review.GetDbTransaction(), ct);
        Assert.Equal(new[] { sleepingId, extra.Id }.Order(), await verification.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == participantId)
            .Select(t => t.TicketTypeId).OrderBy(id => id).ToArrayAsync(ct));
        await review.CommitAsync(ct);
        await using var ticketDb = new TicketsDbContext(database.TicketsOptions);
        await new TicketAssignmentEditor(ticketDb).ReplaceAsync(participantId, [historicId, historicId], ct);
        Assert.Equal(historicId, await verification.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == participantId)
            .Select(t => t.TicketTypeId).SingleAsync(ct));
    }
}
