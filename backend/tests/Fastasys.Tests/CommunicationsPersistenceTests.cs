using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Communications.Templates;
using Fastasys.Modules.Communications.Contracts;
using Fastasys.Modules.Communications.History;
using Fastasys.Modules.Communications.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Fastasys.Tests;

public sealed class CommunicationsPersistenceTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveTemplateRevisionAndSupportForeignKeys()
    {
        const string previous = "20261228135022_TransferBoardgamesOwnership";
        const string transfer = "20261228140043_TransferCommunicationsOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var legacy = new FastasysDbContext(database.Options);
        await legacy.GetService<IMigrator>().MigrateAsync(previous, ct);
        var user = new User { Username = "Existing", Email = "existing@example.invalid", PasswordHash = "not-a-password" };
        user.Id = await PostgresTestDatabase.InsertLegacyUserAsync(legacy, user, ct);
        await using var communications = new CommunicationsDbContext(database.CommunicationsOptions);
        var editor = new EmailTemplateEditor(communications);
        var template = await editor.UpdateAsync("payment-confirmation", "en", new("Existing", "{{firstName}} {{amount}}", 0), ct);
        Assert.Equal(EmailTemplateStatus.Success, template.Status);
        var history = new CommunicationsHistory(communications);
        var actor = new SupportActor(user.Id, user.Username, false);
        var ticket = await history.CreateTicketAsync(actor, "Existing ticket", "Existing body", ct);
        Assert.True(await history.AddMessageAsync(actor, ticket.Id, "Existing reply", ct));
        var table = await TableId();

        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => communications.Database.MigrateAsync(ct));
        Assert.Empty(await communications.Database.GetAppliedMigrationsAsync(ct));
        await legacy.Database.MigrateAsync(ct);
        await communications.Database.MigrateAsync(ct);
        Assert.Equal(
            ["20261228140046_AdoptExistingCommunications", "20261228222101_ProtectSupportHistoryOnUserDeletion"],
            await communications.Database.GetAppliedMigrationsAsync(ct)
        );
        Assert.False(legacy.Database.HasPendingModelChanges());
        Assert.False(communications.Database.HasPendingModelChanges());
        var migration = legacy.GetService<IMigrationsAssembly>().CreateMigration(
            legacy.GetService<IMigrationsAssembly>().Migrations[transfer], legacy.Database.ProviderName!);
        Assert.Empty(migration.UpOperations);
        Assert.Empty(migration.DownOperations);
        await AssertPreserved();

        await communications.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.GetService<IMigrator>().MigrateAsync(previous, ct);
        await AssertPreserved();
        await legacy.Database.MigrateAsync(ct);
        await communications.Database.MigrateAsync(ct);
        await communications.Database.MigrateAsync(ct);
        await AssertPreserved();

        // The current owner protects support history from user deletion.
        legacy.Users.Attach(user);
        legacy.Users.Remove(user);
        await Assert.ThrowsAsync<DbUpdateException>(() => legacy.SaveChangesAsync(ct));
        legacy.ChangeTracker.Clear();
        await AssertPreserved();

        // Rolling back protection restores the previous PostgreSQL cascade without deleting history itself.
        await communications.GetService<IMigrator>().MigrateAsync("20261228140046_AdoptExistingCommunications", ct);
        await AssertPreserved();
        legacy.Users.Attach(user);
        legacy.Users.Remove(user);
        await legacy.SaveChangesAsync(ct);
        Assert.False(await communications.Tickets.AnyAsync(ct));
        Assert.False(await communications.TicketMessages.AnyAsync(ct));
        Assert.True(await communications.EmailTemplateOverrides.AnyAsync(ct));

        Task<long> TableId() => legacy.Database.SqlQueryRaw<long>(
            """SELECT 'email_template_overrides'::regclass::oid::bigint AS "Value" """).SingleAsync(ct);

        async Task AssertPreserved()
        {
            Assert.Equal(table, await TableId());
            var stored = await editor.GetAsync("payment-confirmation", "en", ct);
            Assert.Equal(1, stored.Value!.Revision);
            Assert.Equal("Existing", stored.Value.Subject);
            var saved = Assert.Single(await history.TicketsAsync(actor, ct));
            Assert.Equal(ticket with { CreatedAt = saved.CreatedAt }, saved);
            Assert.Equal(ticket.CreatedAt, saved.CreatedAt, TimeSpan.FromTicks(10));
            Assert.Equal("Existing reply", (await communications.TicketMessages.AsNoTracking().SingleAsync(ct)).Content);
        }
    }
}
