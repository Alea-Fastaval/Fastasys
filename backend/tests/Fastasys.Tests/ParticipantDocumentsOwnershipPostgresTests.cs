using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.IdCards;
using Fastasys.ApiService.Modules.Participants.Photo;
using ParticipantsDbContext = Fastasys.Modules.Participants.Persistence.ParticipantsDbContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace Fastasys.Tests;

public sealed class ParticipantDocumentsOwnershipPostgresTests
{
    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveDocumentsLookupsAndTemplateFallback()
    {
        const string previousOwnership = "20261228191346_TransferBankPaymentOwnership";
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateAsync(ct);
        await using var host = new FastasysDbContext(database.Options);
        var legacy = host.GetService<IMigrator>();
        await legacy.MigrateAsync(previousOwnership, ct);
        var identity = await Identities();
        Assert.Equal(5, identity.Length);
        var template = new IdCardTemplate
        {
            Name = "Legacy",
            Background = [1, 2, 3],
            BackgroundContentType = "image/png",
            Width = 1,
            Height = 1,
            Items = [new IdCardTemplateItem { Type = IdCardItemType.Text, DataSource = IdCardDataSource.Name }]
        };
        var category = await host.ParticipantCategories.SingleAsync(row => row.Id == ParticipantCategory.OrganizerId, ct);
        category.IdCardTemplate = template;
        var participant = new Participant { FirstName = "Test", CategoryId = category.Id, IdCardTemplate = template };
        host.Participants.Add(participant);
        await host.SaveChangesAsync(ct);
        host.ParticipantPhotos.Add(new ParticipantPhoto { ParticipantId = participant.Id, Original = [7], Cropped = [8], OriginalContentType = "image/png", CroppedContentType = "image/png", UpdatedAt = DateTime.UtcNow });
        await host.SaveChangesAsync(ct);

        await using var owner = new ParticipantsDbContext(database.ParticipantsOptions);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => owner.Database.MigrateAsync(ct));
        await legacy.MigrateAsync(cancellationToken: ct);
        await owner.Database.MigrateAsync(ct);
        Assert.False(owner.Database.HasPendingModelChanges());
        Assert.False(host.Database.HasPendingModelChanges());
        Assert.Equal(identity, await Identities());
        Assert.Equal(await host.Countries.CountAsync(ct), await owner.Countries.CountAsync(ct));
        Assert.Equal("Danmark", (await owner.Countries.SingleAsync(row => row.Code == "DK", ct)).NameDanish);
        var templates = new IdCardTemplateOperations(owner);
        Assert.Equal("Legacy", (await templates.GetAsync(template.Id))!.Name);
        Assert.Equal(IdCardDataSource.Name, Assert.Single((await templates.GetAsync(template.Id))!.Items).DataSource);
        var photos = new ParticipantPhotoOperations(owner);
        Assert.Equal(new byte[] { 8 }, (await photos.ReadAsync(participant.Id, true))!.Bytes);
        await using (var transaction = await host.Database.BeginTransactionAsync(ct))
        {
            await photos.RemoveAsync(participant.Id, transaction.GetDbTransaction(), ct);
            Assert.Empty(await host.ParticipantPhotos.AsNoTracking().ToListAsync(ct));
            await transaction.RollbackAsync(ct);
        }
        Assert.Equal(new byte[] { 7 }, (await photos.ReadAsync(participant.Id, false))!.Bytes);
        Assert.True(await templates.DeleteAsync(template.Id));
        Assert.Null((await host.Participants.AsNoTracking().SingleAsync(ct)).IdCardTemplateId);
        Assert.Null((await host.ParticipantCategories.AsNoTracking().SingleAsync(row => row.Id == category.Id, ct)).IdCardTemplateId);
        Assert.Empty(await host.IdCardTemplateItems.AsNoTracking().ToListAsync(ct));
        await owner.GetService<IMigrator>().MigrateAsync("0", ct);
        await legacy.MigrateAsync(previousOwnership, ct);
        Assert.Equal(identity, await Identities());
        Assert.Equal(new byte[] { 8 }, (await host.ParticipantPhotos.AsNoTracking().SingleAsync(ct)).Cropped);

        Task<long[]> Identities() => host.Database.SqlQueryRaw<long>(
            """SELECT oid::bigint AS "Value" FROM pg_class WHERE relname IN ('id_card_templates','id_card_template_items','participant_photos','participant_categories','countries') ORDER BY relname""").ToArrayAsync(ct);
    }
}
