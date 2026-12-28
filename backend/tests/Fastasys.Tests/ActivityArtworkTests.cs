using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Modules.Activities.Artwork;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public sealed class ActivityArtworkTests(PostgresHttpFixture fixture) : IClassFixture<PostgresHttpFixture>
{
    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> factory => fixture.Factory;

    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg=="
    );

    [PostgresFact]
    public async Task PrivateCoverCanOnlyBeReadByActivityViewersAndChangedByEditors()
    {
        var ct = TestContext.Current.CancellationToken;
        var helper = new TestHelper(factory);
        var id = await AddActivity(ct);
        var path = Staff(id);
        using var visitor = factory.CreateClient();
        using var unrelated = await helper.CreateClientWithPrivilegeAsync("participant_view");
        using var viewer = await helper.CreateClientWithPrivilegeAsync("activity_view");
        using var editor = await helper.CreateClientWithPrivilegeAsync("activity_edit");

        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unrelated.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(viewer, path, Png, "", false, ct)).StatusCode);

        using var upload = await Upload(editor, path, Png, "Tryllebogen", false, ct);
        upload.EnsureSuccessStatusCode();
        var original = await upload.Content.ReadFromJsonAsync<ActivityArtworkDto>(ct);
        Assert.NotNull(original);
        Assert.Equal("Tryllebogen", original.AltText);
        Assert.False(original.IsPublic);
        Assert.Equal("image/png", original.ContentType);
        Assert.Equal(1, original.Width);

        using var metadata = await viewer.GetAsync(path, ct);
        Assert.True(metadata.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain("bytes", await metadata.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);
        using var content = await viewer.GetAsync(path + "/content", ct);
        Assert.Equal(Png, await content.Content.ReadAsByteArrayAsync(ct));
        Assert.Equal("image/png", content.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", Assert.Single(content.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Public(id) + "/content", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await editor.DeleteAsync(path, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(path + "/content", ct)).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var target = id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var audit = await db.AuditEntries.Where(row => row.TargetType == "activityArtwork" && row.TargetId == target)
            .OrderBy(row => row.Id).ToArrayAsync(ct);
        Assert.Equal(new[] { "create", "delete" }, audit.Select(row => row.Action));
        Assert.All(audit, row => Assert.Null(row.ChangedFields));

    }

    [PostgresFact]
    public async Task PublicCoverIsExplicitlyOptedInAndImmediatelyPrivateWhenActivityBecomesHidden()
    {
        var ct = TestContext.Current.CancellationToken;
        var id = await AddActivity(ct);
        var path = Staff(id);
        using var visitor = factory.CreateClient();
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_edit");

        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(editor, path, Png, "   ", true, ct)).StatusCode);
        using var upload = await Upload(editor, path, Png, "Et billede af en tryllebog", true, ct);
        upload.EnsureSuccessStatusCode();

        var visible = await visitor.GetFromJsonAsync<ActivityArtworkDto>(Public(id), ct);
        Assert.NotNull(visible);
        Assert.Equal("Et billede af en tryllebog", visible.AltText);
        Assert.Equal(Png, await visitor.GetByteArrayAsync(Public(id) + "/content", ct));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var activity = await db.Activities.FindAsync([id], ct);
        Assert.NotNull(activity);
        activity.IsHidden = true;
        await db.SaveChangesAsync(ct);

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Public(id), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Public(id) + "/content", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Upload(editor, path, Png, "Ny tekst", true, ct)).StatusCode);
        Assert.Equal(visible, await editor.GetFromJsonAsync<ActivityArtworkDto>(path, ct));

        activity.IsHidden = false;
        activity.Type = ActivityType.System;
        await db.SaveChangesAsync(ct);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Public(id) + "/content", ct)).StatusCode);
    }

    [PostgresFact]
    public async Task InvalidReplacementDoesNotOverwritePriorArtwork()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Staff(await AddActivity(ct));
        using var editor = await new TestHelper(factory).CreateClientWithPrivilegeAsync("activity_edit");
        using var first = await Upload(editor, path, Png, "Første", false, ct);
        first.EnsureSuccessStatusCode();
        var original = await first.Content.ReadFromJsonAsync<ActivityArtworkDto>(ct);
        Assert.NotNull(original);

        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(editor, path, "<svg/>"u8.ToArray(), "Andet", false, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload(editor, path, Png[..^12], "Andet", false, ct)).StatusCode);
        Assert.Equal(original, await editor.GetFromJsonAsync<ActivityArtworkDto>(path, ct));

        using var second = await Upload(editor, path, Png, "Andet", false, ct);
        second.EnsureSuccessStatusCode();
        var replaced = await second.Content.ReadFromJsonAsync<ActivityArtworkDto>(ct);
        Assert.NotNull(replaced);
        Assert.NotEqual(original.Version, replaced.Version);
        Assert.Equal("Andet", replaced.AltText);
    }

    private async Task<int> AddActivity(CancellationToken ct)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var activity = new Activity { Title = "Syntetisk designscenarie" };
        db.Activities.Add(activity);
        await db.SaveChangesAsync(ct);
        return activity.Id;
    }

    private static string Staff(int id) => $"/api/activities/{id}/artwork";
    private static string Public(int id) => $"/api/public/activities/{id}/artwork";

    private static async Task<HttpResponseMessage> Upload(
        HttpClient client, string path, byte[] bytes, string altText, bool isPublic, CancellationToken ct
    )
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(bytes), "file", "cover.png");
        form.Add(new StringContent(altText), "altText");
        form.Add(new StringContent(isPublic ? "true" : "false"), "isPublic");
        return await client.PutAsync(path, form, ct);
    }
}
