using Fastasys.Modules.Signup;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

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
    public async Task ExistingEventPagesWithNoConfigurationCanBeProvisionedWithoutReplacingAnything()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new SignupDbContext(database.SignupOptions);
        const string currentDefinition = """{"order":2,"sections":[{"items":[{"type":"text_input","infosys_id":"country","required":true,"autocomplete":{"list":"countries","mode":"exhaustive","value":"code"}}]}]}""";
        var pages = SignupFormSeed.ReadResources("pages");
        db.SignupFormPages.AddRange(pages.Select(page => new Fastasys.ApiService.Data.Entities.SignupFormPage
        {
            Key = page.Key,
            Definition = page.Key == "practical" ? currentDefinition : SignupFormSeed.PageFromSeed(page.Key, page.Json),
            Revision = 7,
        }));
        await db.SaveChangesAsync(Ct);
        var original = await db.SignupFormPages.AsNoTracking().ToDictionaryAsync(page => page.Key, Ct);

        Assert.Equal((0, 8), await SignupFormSeed.ProvisionAsync(new SignupFormData(db), Ct));
        var after = await db.SignupFormPages.AsNoTracking().ToDictionaryAsync(page => page.Key, Ct);
        foreach (var (key, page) in original)
            Assert.Equal((page.Definition, page.Revision), (after[key].Definition, after[key].Revision));
        Assert.Equal(8, await db.SignupConfigModules.CountAsync(Ct));
        Assert.Equal((0, 0), await SignupFormSeed.ProvisionAsync(new SignupFormData(db), Ct));
    }

    [PostgresFact]
    public async Task CoreRepairAddsMissingControlsAndRulesOnlyAndKeepsExistingEdits()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new SignupDbContext(database.SignupOptions);
        const string practical = """{"slug":{"da":"Praktisk","en":"Practical"},"title":{"da":"Praktisk information","en":"Practical information"},"order":2,"sections":[{"items":[{"type":"paragraph","text":{"da":"Behold denne tekst","en":"Keep this text"}},{"type":"text_input","text":{"da":"Land","en":"Country"},"infosys_id":"country","required":true,"autocomplete":{"list":"countries","mode":"exhaustive","value":"code"}}]}]}""";
        const string junior = """{"slug":{"da":"Junior","en":"Junior"},"title":{"da":"Fastaval Junior","en":"Fastaval Junior"},"order":3,"sections":[{"items":[{"type":"text_input","infosys_id":"junior:contact_name","text":{"da":"Voksen kontaktperson","en":"Adult contact"},"required":true}]}]}""";
        const string organizer = """{"slug":{"da":"Arrangør","en":"Organizer"},"title":{"da":"Arrangør","en":"Organizer"},"order":4,"display_logic":[{"type":"default","status":"disabled"},{"type":"field_compare","status":"normal","input":"participant","compare":"equals","value":"Arrangør"}],"sections":[{"items":[{"type":"text_input","infosys_id":"work_area","text":{"da":"Arrangørområde","en":"Organizer area"},"required":true,"autocomplete":{"list":"organizer_categories","mode":"exhaustive","value":"id"}}]}]}""";
        db.SignupFormPages.AddRange(
            new() { Key = "practical", Definition = practical, Revision = 2 },
            new() { Key = "junior", Definition = junior, Revision = 4 },
            new() { Key = "organizer", Definition = organizer, Revision = 5 }
        );
        const string existingMain = """{"age_kid":15,"age_young":21,"operatorEdit":"Keep"}""";
        db.SignupConfigModules.Add(new() { Key = "main", Definition = existingMain, Revision = 6 });
        await db.SaveChangesAsync(Ct);

        var controller = new SignupFormController(new SignupFormData(db), NullLogger<SignupFormController>.Instance);
        var response = await controller.Repair(new RepairSignupFormDto(true), Ct);
        Assert.Equal(new SignupFormRepairResultDto(2, 7), Assert.IsType<SignupFormRepairResultDto>(
            Assert.IsType<OkObjectResult>(response.Result).Value));
        var repaired = await db.SignupFormPages.AsNoTracking().ToDictionaryAsync(page => page.Key, Ct);
        var practicalPage = SignupFormJson.ParsePage(repaired["practical"].Definition);
        Assert.Equal(3, repaired["practical"].Revision);
        Assert.Single(practicalPage.Sections!, section => section.Module == "pronouns");
        Assert.Single(practicalPage.Sections!.SelectMany(section => section.Items ?? []), item => item.FieldKey == "participant");
        Assert.Contains("Behold denne tekst", repaired["practical"].Definition);
        Assert.Contains("countries", repaired["practical"].Definition);
        Assert.Equal(5, repaired["junior"].Revision);
        Assert.Contains("Juniordeltager", repaired["junior"].Definition);
        Assert.Equal((organizer, 5), (repaired["organizer"].Definition, repaired["organizer"].Revision));
        var main = await db.SignupConfigModules.AsNoTracking().SingleAsync(module => module.Key == "main", Ct);
        Assert.Equal((existingMain, 6), (main.Definition, main.Revision));
        Assert.False((await db.SignupSettings.AsNoTracking().SingleAsync(Ct)).IsOpen);

        Assert.Equal((0, 0), await SignupFormSeed.RepairMissingCoreAsync(new SignupFormData(db), Ct));
        var after = await db.SignupFormPages.AsNoTracking().ToDictionaryAsync(page => page.Key, Ct);
        foreach (var (key, page) in repaired)
            Assert.Equal((page.Definition, page.Revision), (after[key].Definition, after[key].Revision));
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
