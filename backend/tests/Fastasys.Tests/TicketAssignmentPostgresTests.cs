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
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        int participantId, historicId, sleepingId;
        var day = new DateOnly(2027, 3, 24);
        await using (var setup = new FastasysDbContext(database.Options))
        {
            await setup.Database.MigrateAsync(ct);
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
            await writes.StageReplaceAsync(participantId, [sleepingId], ct);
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
            writes.StageReviewedReplacement(participantId, [historicId], [historicId, sleepingId, sleepingId]);
            await confirmed.SaveChangesAsync(ct);
            Assert.True(await facts.SleepsOnPremisesAsync(participantId, ct));
            Assert.Equal(350, TicketPriceRules.Entry(await facts.ReadPricesAsync(participantId, ct)));
        }
        await using (var removal = new FastasysDbContext(database.Options))
        {
            await using var transaction = await removal.Database.BeginTransactionAsync(ct);
            var writes = ParticipantModuleTestServices.Resolve<ITicketAssignmentWrites>(removal);
            writes.StageRemoval(participantId);
            await removal.SaveChangesAsync(ct);
            await transaction.RollbackAsync(ct);
        }
        await using var verification = new FastasysDbContext(database.Options);
        Assert.Equal(2, await verification.ParticipantTickets.CountAsync(t => t.ParticipantId == participantId, ct));
    }
}
