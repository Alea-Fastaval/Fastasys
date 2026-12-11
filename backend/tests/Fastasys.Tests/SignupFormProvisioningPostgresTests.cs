using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class SignupFormProvisioningPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task ProvisioningSeedsOnlySignupDefinitionsAndIsSafeToRerunConcurrently()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new InfosysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        var usersBefore = await db.Users.CountAsync(Ct);
        var participantsBefore = await db.Participants.CountAsync(Ct);
        Assert.False((await db.SignupSettings.AsNoTracking().SingleAsync(Ct)).IsOpen);
        Assert.Empty(await db.SignupFormPages.ToListAsync(Ct));
        Assert.Empty(await db.SignupConfigModules.ToListAsync(Ct));

        await using var otherDb = new InfosysDbContext(database.Options);
        var runs = await Task.WhenAll(SignupFormSeed.ProvisionAsync(db, Ct), SignupFormSeed.ProvisionAsync(otherDb, Ct));

        Assert.Contains((11, 8), runs);
        Assert.Contains((0, 0), runs);
        Assert.Equal(11, await db.SignupFormPages.CountAsync(Ct));
        Assert.Equal(8, await db.SignupConfigModules.CountAsync(Ct));
        Assert.Equal(usersBefore, await db.Users.CountAsync(Ct));
        Assert.Equal(participantsBefore, await db.Participants.CountAsync(Ct));
        Assert.False((await db.SignupSettings.AsNoTracking().SingleAsync(Ct)).IsOpen);
    }

    [PostgresFact]
    public async Task ProvisioningOnlyFillsEmptyTablesAndPreservesPreviouslyEditedSections()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new InfosysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        var approvedPage = SignupFormSeed.ReadResources("pages").Single(page => page.Key == "welcome");
        var editedDefinition = SignupFormSeed
            .PageFromSeed(approvedPage.Key, approvedPage.Json)
            .Replace("Velkommen", "Arrangørens velkomst", StringComparison.Ordinal);

        db.SignupFormPages.Add(new() { Key = approvedPage.Key, Definition = editedDefinition, Revision = 4 });
        await db.SaveChangesAsync(Ct);

        Assert.Equal((0, 8), await SignupFormSeed.ProvisionAsync(db, Ct));
        var storedPage = await db.SignupFormPages.AsNoTracking().SingleAsync(Ct);
        Assert.Contains("Arrangørens velkomst", storedPage.Definition);
        Assert.Equal(4, storedPage.Revision);

        db.SignupConfigModules.Remove(await db.SignupConfigModules.SingleAsync(module => module.Key == "hero", Ct));
        await db.SaveChangesAsync(Ct);
        Assert.Equal((0, 0), await SignupFormSeed.ProvisionAsync(db, Ct));
        Assert.False(await db.SignupConfigModules.AnyAsync(module => module.Key == "hero", Ct));
    }
}
