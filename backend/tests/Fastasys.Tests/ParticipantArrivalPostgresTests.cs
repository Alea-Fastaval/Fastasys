using Fastasys.ApiService.Modules.Payments.Contracts;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class ParticipantArrivalPostgresTests
{
    [PostgresFact]
    public async Task CheckInDuplicateAndUndoPreserveChosenNameAndSettlementAcrossContexts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        var clock = new FixedClock(new DateTimeOffset(2027, 3, 24, 9, 0, 0, TimeSpan.Zero));
        var convention = Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) });
        int id;
        await using (var setup = new FastasysDbContext(database.Options))
        {
            await setup.Database.MigrateAsync(ct);
            var person = new Participant { FirstName = "Legal", LastName = "Name", Nickname = "Chosen", AmountPaid = 300, PaymentNote = "Initial" };
            setup.Add(new ParticipantTicket { Participant = person, TicketType = new() { Name = "Synthetic ticket", Kind = TicketKind.Entrance, IsAllConvention = true, Price = 450 } });
            await setup.SaveChangesAsync(ct);
            id = person.Id;
        }
        CheckInController Controller(FastasysDbContext db) => new(
            new RecordArrival(db, convention, clock, ParticipantModuleTestServices.Resolve<IArrivalFacts>(db), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(db), new CheckInChangeSpy()), NullLogger<CheckInController>.Instance);

        await using (var first = new FastasysDbContext(database.Options))
        {
            var result = Assert.IsType<CheckInResultDto>(Assert.IsType<OkObjectResult>((await Controller(first).CheckInParticipant(id, new() { AddPaymentNote = true }, ct)).Result).Value);
            Assert.Equal("Chosen", result.Name);
            Assert.Equal(150, result.Balance);
        }
        await using (var second = new FastasysDbContext(database.Options))
        {
            var refused = await Controller(second).CheckInParticipant(id, new() { AddPaymentNote = true }, ct);
            Assert.IsType<ConflictObjectResult>(refused.Result);
            var persisted = await second.Participants.AsNoTracking().SingleAsync(p => p.Id == id, ct);
            Assert.Equal(450, persisted.AmountPaid);
            Assert.Equal(150, persisted.CheckInBalance);
            Assert.Equal(clock.GetUtcNow().UtcDateTime, persisted.CheckedInAt);
            Assert.Equal("Initial\nDeltageren har betalt 150 ved checkin 2027-03-24", persisted.PaymentNote);
        }
        await using (var undo = new FastasysDbContext(database.Options))
        {
            var result = Assert.IsType<CheckInUndoResultDto>(Assert.IsType<OkObjectResult>((await Controller(undo).Undo(new(id.ToString()), ct)).Result).Value);
            Assert.Equal("Chosen", result.Name);
        }
        await using var verification = new FastasysDbContext(database.Options);
        var after = await verification.Participants.AsNoTracking().SingleAsync(p => p.Id == id, ct);
        Assert.Null(after.CheckedInAt);
        Assert.Null(after.CheckInBalance);
        Assert.Equal(300, after.AmountPaid);
        Assert.Equal("Initial\nDeltageren har betalt 150 ved checkin 2027-03-24", after.PaymentNote);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
