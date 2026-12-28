using Fastasys.Modules.Signup;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class SignupFormProvisioningPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task ProvisioningSeedsOnlySignupDefinitionsAndIsSafeToRerunConcurrently()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new SignupDbContext(database.SignupOptions);
        await using var host = new FastasysDbContext(database.Options);
        var usersBefore = await host.Users.CountAsync(Ct);
        var participantsBefore = await host.Participants.CountAsync(Ct);
        Assert.False((await db.SignupSettings.AsNoTracking().SingleAsync(Ct)).IsOpen);
        Assert.Empty(await db.SignupFormPages.ToListAsync(Ct));
        Assert.Empty(await db.SignupConfigModules.ToListAsync(Ct));

        await using var otherDb = new SignupDbContext(database.SignupOptions);
        var runs = await Task.WhenAll(SignupFormSeed.ProvisionAsync(new SignupFormData(db), Ct), SignupFormSeed.ProvisionAsync(new SignupFormData(otherDb), Ct));

        Assert.Contains((11, 8), runs);
        Assert.Contains((0, 0), runs);
        Assert.Equal(11, await db.SignupFormPages.CountAsync(Ct));
        Assert.Equal(8, await db.SignupConfigModules.CountAsync(Ct));
        Assert.Equal(usersBefore, await host.Users.CountAsync(Ct));
        Assert.Equal(participantsBefore, await host.Participants.CountAsync(Ct));
        Assert.False((await db.SignupSettings.AsNoTracking().SingleAsync(Ct)).IsOpen);
    }

    [PostgresFact]
    public async Task PartialCatalogRequiresOptInAndPreservesCustomPagesAndEdits()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new SignupDbContext(database.SignupOptions);
        var seedPages = SignupFormSeed.ReadResources("pages");
        var welcome = seedPages.Single(page => page.Key == "welcome");
        var edited = SignupFormJson.ParsePage(SignupFormSeed.PageFromSeed(welcome.Key, welcome.Json));
        var existingWelcome = SignupFormJson.Serialize(edited with { Order = 9 });
        var custom = SignupFormJson.Serialize(edited with { Order = 23 });
        const string customModule = """{"organizerEdit":"Keep this"}""";
        db.SignupFormPages.AddRange(
            new() { Key = "welcome", Definition = existingWelcome, Revision = 4 },
            new() { Key = "organizer-page", Definition = custom, Revision = 2 }
        );
        db.SignupConfigModules.Add(new() { Key = "main", Definition = customModule, Revision = 3 });
        await db.SaveChangesAsync(Ct);

        var originalPages = await db.SignupFormPages.AsNoTracking().ToDictionaryAsync(page => page.Key, Ct);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => SignupFormSeed.ProvisionAsync(new SignupFormData(db), Ct));
        Assert.Contains("No changes made", refusal.Message);
        Assert.Equal(2, await db.SignupFormPages.CountAsync(Ct));
        Assert.Equal(1, await db.SignupConfigModules.CountAsync(Ct));

        Assert.Equal((10, 7), await SignupFormSeed.ProvisionAsync(new SignupFormData(db), Ct, addMissing: true));
        var pages = await db.SignupFormPages.AsNoTracking().ToListAsync(Ct);
        var savedWelcome = pages.Single(page => page.Key == "welcome");
        var savedCustom = pages.Single(page => page.Key == "organizer-page");
        var savedConfig = await db.SignupConfigModules.AsNoTracking().SingleAsync(module => module.Key == "main", Ct);
        Assert.Equal((originalPages["welcome"].Definition, 4), (savedWelcome.Definition, savedWelcome.Revision));
        Assert.Equal((originalPages["organizer-page"].Definition, 2), (savedCustom.Definition, savedCustom.Revision));
        Assert.Equal("Keep this", SignupFormJson.ParseConfig(savedConfig.Definition)["organizerEdit"]!.GetValue<string>());
        Assert.Equal(3, savedConfig.Revision);
        var added = pages.Where(page => page.Key is not ("welcome" or "organizer-page"))
            .OrderBy(page => SignupFormJson.ParsePage(page.Definition).Order).ToArray();
        var expectedOrder = seedPages.Where(page => page.Key != "welcome")
            .OrderBy(page => SignupFormJson.ParsePage(page.Json).Order)
            .ThenBy(page => page.Key, StringComparer.Ordinal)
            .Select(page => page.Key);
        Assert.Equal(expectedOrder, added.Select(page => page.Key));
        Assert.All(added, page => Assert.True(SignupFormJson.ParsePage(page.Definition).Order > 23));
        Assert.Equal((0, 0), await SignupFormSeed.ProvisionAsync(new SignupFormData(db), Ct, addMissing: true));
        Assert.False((await db.SignupSettings.AsNoTracking().SingleAsync(Ct)).IsOpen);
    }
}
