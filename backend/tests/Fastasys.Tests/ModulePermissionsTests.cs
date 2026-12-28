using Fastasys.ApiService.Modules.HeroForce.Shifts;
using Fastasys.Modules.AnnualCalendar.Contracts;
using Fastasys.Modules.AnnualCalendar.Persistence;
using Fastasys.ApiService.Modules.Boardgames;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.Tests.testHelpers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class ModulePermissionsTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestHelper _testHelper = new(factory);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("participant_view", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("hero_force_view", HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("hero_force_edit", HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Forbidden)]
    public async Task HeroForceBaseReadAndEditDoNotGrantNamedCoordination(
        string privilege, HttpStatusCode read, HttpStatusCode create, HttpStatusCode coordinate)
    {
        using var client = await _testHelper.CreateClientWithPrivilegeAsync(privilege);
        const string url = "/api/hero-force";
        using var categories = await client.GetAsync($"{url}/categories", Ct);
        using var shifts = await client.GetAsync($"{url}/shifts", Ct);
        using var createShift = await client.PostAsJsonAsync($"{url}/shifts",
            new CreateHeroForceShiftDto(-1, "Test", "Test", DateTime.UnixEpoch, DateTime.UnixEpoch.AddHours(1), 2), Ct);
        using var overview = await client.GetAsync($"{url}/coordination", Ct);
        Assert.Equal(read, categories.StatusCode);
        Assert.Equal(read, shifts.StatusCode);
        Assert.Equal(create, createShift.StatusCode);
        Assert.Equal(coordinate, overview.StatusCode);
    }

    [Theory]
    [InlineData("activity_view", HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("boardgame_view", HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("boardgame_edit", HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    [InlineData("boardgame_distribute_edit", HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.NotFound)]
    public async Task BoardgameCatalogDoesNotGrantNamedLoansOrDistribution(
        string privilege, HttpStatusCode catalog, HttpStatusCode loans, HttpStatusCode distribution)
    {
        using var client = await _testHelper.CreateClientWithPrivilegeAsync(privilege);
        const string url = "/api/boardgames";
        using var list = await client.GetAsync(url, Ct);
        using var loanList = await client.GetAsync($"{url}/loans", Ct);
        using var checkout = await client.PostAsJsonAsync($"{url}/-1/checkout", new CheckoutBoardgameDto(1), Ct);
        using var gameReturn = await client.PostAsJsonAsync($"{url}/-1/return", new { }, Ct);
        Assert.Equal(catalog, list.StatusCode);
        Assert.Equal(loans, loanList.StatusCode);
        Assert.Equal(distribution, checkout.StatusCode);
        Assert.Equal(distribution, gameReturn.StatusCode);
    }

    [Fact]
    public async Task CalendarEditorCanMaintainEntriesButOnlyAdminCanChangePublication()
    {
        const string url = "/api/annual-calendar";
        const string publicUrl = "/api/public/annual-calendar";
        using var reader = await _testHelper.CreateClientWithPrivilegeAsync("activity_view");
        using var editor = await _testHelper.CreateClientWithPrivilegeAsync("annual_calendar_edit");
        using var guest = factory.CreateClient();
        var publicList = await guest.GetFromJsonAsync<JsonElement>(publicUrl, Ct);
        var year = publicList.GetProperty("year").GetInt32();
        var name = $"Deadline {Guid.NewGuid():N}";
        var input = new AnnualCalendarInput(year, name, null, null, null, "deadline",
            new DateOnly(year, 1, 15), null, null, IsPublic: true);
        using var read = await reader.GetAsync(url, Ct);
        using var write = await reader.PostAsJsonAsync(url, input, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);

        using var created = await editor.PostAsJsonAsync(url, input, Ct);
        created.EnsureSuccessStatusCode();
        var draft = (await created.Content.ReadFromJsonAsync<AnnualCalendarEntryDto>(Ct))!;
        Assert.False(draft.IsPublic);
        var all = await editor.GetFromJsonAsync<JsonElement>(url, Ct);
        Assert.Contains(all.GetProperty("entries").EnumerateArray(), entry => entry.GetProperty("id").GetInt32() == draft.Id);
        Assert.DoesNotContain((await guest.GetFromJsonAsync<JsonElement>(publicUrl, Ct)).GetProperty("entries").EnumerateArray(),
            entry => entry.GetProperty("id").GetInt32() == draft.Id);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var calendar = scope.ServiceProvider.GetRequiredService<AnnualCalendarDbContext>();
        var publishedByAdmin = await calendar.AnnualCalendarEntries.FindAsync([draft.Id], Ct);
        Assert.NotNull(publishedByAdmin);
        publishedByAdmin.IsPublic = true;
        await calendar.SaveChangesAsync(Ct);

        using var updated = await editor.PutAsJsonAsync($"{url}/{draft.Id}",
            input with { TitleDa = "Ny titel", IsPublic = false, Stamp = draft.Stamp }, Ct);
        updated.EnsureSuccessStatusCode();
        var entryAfter = (await updated.Content.ReadFromJsonAsync<AnnualCalendarEntryDto>(Ct))!;
        Assert.True(entryAfter.IsPublic);
        Assert.Equal("Ny titel", entryAfter.TitleDa);
        using var deleted = await editor.DeleteAsync($"{url}/{draft.Id}?stamp={entryAfter.Stamp}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var editorSession = await editor.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        Assert.Contains("annual_calendar_edit", editorSession.GetProperty("privileges").Deserialize<string[]>()!);
        var editorId = int.Parse(editorSession.GetProperty("userId").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        var grant = await db.UserRoles.SingleAsync(link => link.UserId == editorId, Ct);
        db.UserRoles.Remove(grant);
        await db.SaveChangesAsync(Ct);

        editorSession = await editor.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        Assert.DoesNotContain("annual_calendar_edit", editorSession.GetProperty("privileges").Deserialize<string[]>()!);
        using var revoked = await editor.GetAsync(url, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
    }
}
