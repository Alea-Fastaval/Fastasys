using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Catalog;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.Modules.Tickets.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class TicketCatalogOwnershipPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveCatalogAndExistingParticipantTicket()
    {
        const string previousOwnership = "20261228172100_TransferFinanceOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var legacy = db.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identities = await Identities();
        Assert.Equal(3, identities.Length);
        var category = new TicketCategory { NameDa = "Eksempel", NameEn = "Example" };
        var type = new TicketType { Name = "Original", Day = new(2027, 3, 24), Kind = TicketKind.Other, TicketCategory = category };
        var participant = new Participant { Id = 9876, FirstName = "Example" };
        db.AddRange(category, type, participant);
        db.ParticipantTickets.Add(new ParticipantTicket { Participant = participant, TicketType = type });
        await db.SaveChangesAsync(ct);
        await using var tickets = new TicketsDbContext(database.TicketsOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => tickets.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await tickets.Database.MigrateAsync(ct);
        Assert.False(tickets.Database.HasPendingModelChanges());
        Assert.Equal(identities, await Identities());
        var catalog = new TicketCatalogOperations(tickets);
        var preserved = await catalog.GetAsync(type.Id, ct);
        Assert.Equal(1, preserved.Value!.SoldCount);
        Assert.Equal(category.Id, preserved.Value.TicketCategoryId);
        Assert.Equal(TicketCatalogStatus.Conflict, (await catalog.DeleteAsync(type.Id, ct)).Status);
        await tickets.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identities, await Identities());
        Assert.True(await db.ParticipantTickets.AnyAsync(t => t.ParticipantId == participant.Id && t.TicketTypeId == type.Id, ct));

        Task<long[]> Identities() => db.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('ticket_categories', 'ticket_types', 'participant_tickets') ORDER BY relname""")
            .ToArrayAsync(ct);
    }
}
