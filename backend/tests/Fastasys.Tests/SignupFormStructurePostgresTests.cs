using Fastasys.Modules.Signup;
using Fastasys.Modules.Signup.Persistence;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Wear.Contracts;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public class SignupFormStructurePostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task AdminAndPublicFormUseSavedOrderAndRetainTheOriginalDefinitions()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await using var owner = new SignupDbContext(database.SignupOptions);
        SignupFormSeed.Seed(new SignupFormData(owner));
        var admin = new SignupFormController(new SignupFormData(owner), NullLogger<SignupFormController>.Instance);
        var before = Value(await admin.GetPages(Ct));
        var practical = await db.SignupFormPages.AsNoTracking().SingleAsync(page => page.Key == "practical", Ct);
        var practicalDefinition = JsonNode.Parse(practical.Definition)!.AsObject();

        var title = new SignupTexts { Danish = "Rejseinfo", English = "Travel information" };
        var slug = new SignupTexts { Danish = "Rejse", English = "Travel" };
        var create = new CreateSignupFormPageDto("travel-info", slug, title);
        var result = await admin.CreatePage(create, Ct);
        var created = Assert.IsType<SignupFormPageDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value);
        Assert.Equal("travel-info", created.Key);
        Assert.Empty(created.Definition.GetProperty("sections").EnumerateArray());
        var read = Value(await admin.GetPage(created.Key, Ct));
        Assert.Equal("Rejse", read.Definition.GetProperty("slug").GetProperty("da").GetString());
        Assert.IsType<ConflictObjectResult>((await admin.CreatePage(create, Ct)).Result);
        Assert.IsType<BadRequestObjectResult>((await admin.CreatePage(create with { Key = "spaces here" }, Ct)).Result);
        Assert.IsType<BadRequestObjectResult>((await admin.CreatePage(create with { Title = new SignupTexts() }, Ct)).Result);

        var withNewPage = Value(await admin.GetPages(Ct));
        Assert.Equal(created.Key, withNewPage.Last().Key);
        Assert.IsType<ConflictObjectResult>(
            (await admin.UpdatePageOrder(new(before.Select(ToVersion).ToArray()), Ct)).Result
        );
        var ordered = withNewPage.Reverse().Select(ToVersion).ToList();
        var reordered = Value(await admin.UpdatePageOrder(new(ordered), Ct));
        Assert.Equal(ordered.Select(entry => entry.Key), reordered.Select(entry => entry.Key));
        Assert.IsType<ConflictObjectResult>((await admin.UpdatePageOrder(new(ordered), Ct)).Result);

        await using var readDb = new FastasysDbContext(database.Options);
        await using var readOwner = new SignupDbContext(database.SignupOptions);
        var readAdmin = new SignupFormController(new SignupFormData(readOwner), NullLogger<SignupFormController>.Instance);
        var saved = Value(await readAdmin.GetPages(Ct));
        Assert.Equal(reordered.Select(page => page with { Modules = null }), saved.Select(page => page with { Modules = null }));
        foreach (var (expected, actual) in reordered.Zip(saved))
            Assert.Equal(expected.Modules, actual.Modules);
        var after = await readDb.SignupFormPages.AsNoTracking().SingleAsync(page => page.Key == "practical", Ct);
        Assert.Equal(practical.Revision + 1, after.Revision);
        var afterDefinition = JsonNode.Parse(after.Definition)!.AsObject();
        practicalDefinition.Remove("order");
        afterDefinition.Remove("order");
        Assert.True(JsonNode.DeepEquals(practicalDefinition, afterDefinition));

        using var guard = new SignupPasswordGuard(Options.Create(new SignupClientOptions()));
        var publicForm = SignupModuleTestServices.Create(readDb, Options.Create(new ConventionOptions()), TimeProvider.System, guard);
        var publicPages = Value(await publicForm.GetPages(Ct));
        Assert.NotEmpty(publicPages);
        Assert.Equal(created.Key, publicPages[0].Key);
        Assert.Equal(
            reordered.Select(page => page.Key).Where(key => publicPages.Any(page => page.Key == key)),
            publicPages.Select(page => page.Key)
        );
    }

    private static SignupFormPageVersionDto ToVersion(SignupFormPageSummaryDto page) => new(page.Key, page.Revision);

    private static T Value<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsType<OkObjectResult>(result.Result).Value);
}
