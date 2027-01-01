using Fastasys.ApiService.Modules.Activities.Wishes;
using Fastasys.ApiService.Modules.Activities.Seats;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data.Seed;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Modules.Participants.IdCards;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.ReadProjections.Participants;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// The previous system: the Read-only role may list, search and view participants (and sees only the personal info on the
// participant page); the roles with ParticipantController/* may also create, change and delete them.
// Fastasys maps that onto the participant_view / participant_edit privileges.
public class ParticipantsAuthorizationTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public ParticipantsAuthorizationTests(TestWebApplicationFactory factory)
    {
        _factory = factory;

        // This class shares its own fixture. EnsureCreated only adds the seed data to an empty database,
        // so add the lookups the participants need if they are missing.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        db.Database.EnsureCreated();
        if (!db.ParticipantCategories.Any())
        {
            db.ParticipantCategories.AddRange(ParticipantLookupSeed.Categories.Select(c => new ParticipantCategory { Id = c.Id, Name = c.Name, IsOrganizer = c.IsOrganizer }));
            db.Countries.Add(new Country { Code = "DK", NameDanish = "Danmark", NameEnglish = "Denmark" });
            db.SaveChanges();
        }
    }

    private Task<HttpClient> CreateClientWithPrivilegeAsync(string privilegeKey) => CreateClientWithPrivilegesAsync(privilegeKey);

    private async Task<HttpClient> CreateClientWithPrivilegesAsync(params string[] privilegeKeys)
    {
        var suffix = Guid.NewGuid().ToString("N");
        const string password = TestHelper.TestPassword;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var role = new Role { Name = $"role-{suffix}" };
            foreach (var privilegeKey in privilegeKeys)
            {
                role.RolePrivileges.Add(new RolePrivilege { Privilege = new Privilege { Name = privilegeKey, Key = privilegeKey } });
            }
            var user = new User
            {
                Username = $"user-{suffix}",
                PasswordHash = TestHelper.TestPasswordHash,
                Email = $"{suffix}@example.invalid",
                IsActive = true
            };
            user.UserRoles.Add(new UserRole { Role = role });
            db.Users.Add(user);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        using var loginScope = _factory.Services.CreateScope();
        var auth = await loginScope.ServiceProvider.GetRequiredService<IAuthService>()
            .LoginAsync(new LoginDto($"user-{suffix}", password));
        Assert.NotNull(auth);

        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        return client;
    }

    [Fact]
    public async Task ParticipantSheetRequiresEditingRightsAndConfirmationOrStaffCheckIn()
    {
        var ct = TestContext.Current.CancellationToken;
        using var editor = await CreateClientWithPrivilegeAsync("participant_edit");
        using var viewer = await CreateClientWithPrivilegesAsync("participant_view", "activity_edit");
        using var checkInOnly = await CreateClientWithPrivilegeAsync("checkin_edit");
        using var anonymous = _factory.CreateClient();
        var participant = new Participant
        {
            FirstName = "Synthetic",
            LastName = "Sheet",
            Email = "not-on-sheet@example.invalid",
            AdminNote = "private-admin-note",
            PaymentNote = "private-payment-note",
            MessageToParticipant = "participant-facing-note",
        };
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        db.Participants.Add(participant);
        await db.SaveChangesAsync(ct);
        var url = $"/api/participants/{participant.Id}/sheet";

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync("/api/participants/0/sheet", ct)).StatusCode);

        var input = new CheckInInputDto(participant.Id.ToString());
        Assert.Equal(HttpStatusCode.OK, (await checkInOnly.PostAsJsonAsync("/api/check-in", input, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await checkInOnly.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(url, ct)).StatusCode);
        using var checkInPreview = await editor.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.OK, checkInPreview.StatusCode);
        Assert.True(checkInPreview.Headers.CacheControl?.NoStore);
        Assert.True((await checkInPreview.Content.ReadFromJsonAsync<ParticipantSheetDto>(ct))?.IsBasedOnStaffCheckIn);
        Assert.Equal(HttpStatusCode.OK, (await checkInOnly.PostAsJsonAsync("/api/check-in/undo", input, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync(url, ct)).StatusCode);

        var draft = new SignupSubmission { Token = Guid.NewGuid().ToString("N"), Participant = participant };
        db.Add(draft);
        await db.SaveChangesAsync(ct);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync(url, ct)).StatusCode);

        draft.ConfirmedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(url, ct)).StatusCode);
        using var response = await editor.GetAsync(url, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var payload = await response.Content.ReadAsStringAsync(ct);
        Assert.Contains("participant-facing-note", payload);
        Assert.DoesNotContain("not-on-sheet@example.invalid", payload);
        Assert.DoesNotContain("private-admin-note", payload);
        Assert.DoesNotContain("private-payment-note", payload);
        Assert.False(JsonDocument.Parse(payload).RootElement.GetProperty("isBasedOnStaffCheckIn").GetBoolean());

        participant.IsAnnulled = true;
        await db.SaveChangesAsync(ct);

        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync(url, ct)).StatusCode);
    }

    private static CreateParticipantDto NewParticipant() => new()
    {
        CategoryId = ParticipantCategory.ParticipantId,
        FirstName = "Adgang",
        LastName = "Testesen",
    };

    [Fact]
    public async Task Anonymous_CannotListParticipants()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/participants", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UserWithoutParticipantPrivilege_IsForbidden()
    {
        var client = await CreateClientWithPrivilegeAsync("activity_edit");
        var ct = TestContext.Current.CancellationToken;

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/participants", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/participants/1", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/participants/options", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/participants/search", new SearchParticipantsDto(null, null), ct)).StatusCode);
    }

    [Fact]
    public async Task ViewPrivilege_CanSearch_ButNotSeeTheNotes()
    {
        var viewer = await CreateClientWithPrivilegeAsync("participant_view");
        var ct = TestContext.Current.CancellationToken;

        var search = await viewer.PostAsJsonAsync("/api/participants/search", new SearchParticipantsDto([new ParticipantSearchStepDto("a", null)], ["email"]), ct);
        var notes = await viewer.PostAsJsonAsync("/api/participants/search", new SearchParticipantsDto(null, ["adminNote"]), ct);

        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, notes.StatusCode);
    }

    [Fact]
    public async Task JuniorOfferActionRequiresNarrowGrantAndParticipantViewWithoutExtraEditRights()
    {
        var ct = TestContext.Current.CancellationToken;
        using var viewer = await CreateClientWithPrivilegesAsync("participant_view", "junior_waitlist_manage");
        using var ordinaryEditor = await CreateClientWithPrivilegeAsync("participant_edit");
        using var offerOnly = await CreateClientWithPrivilegeAsync("junior_waitlist_manage");
        using var anonymous = _factory.CreateClient();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var junior = new Participant { FirstName = "Synthetic reserve", CategoryId = ParticipantCategory.JuniorId };
        db.ParticipantTickets.Add(new ParticipantTicket
        {
            Participant = junior,
            TicketType = new TicketType { Name = "Indgang Junior Reserve", Kind = TicketKind.JuniorReserve, Day = new DateOnly(2027, 3, 24) }
        });
        await db.SaveChangesAsync(ct);
        var url = $"/api/participants/{junior.Id}";
        var allowed = await viewer.GetFromJsonAsync<ParticipantDto>(url, ct);
        Assert.NotNull(allowed);
        Assert.True(allowed.CanOfferJuniorPlace);
        Assert.Null(allowed.Details);
        Assert.False(allowed.CanEdit);
        var review = await viewer.GetAsync(url + "/junior-offer", ct);
        Assert.Equal(HttpStatusCode.OK, review.StatusCode);
        var reviewJson = JsonDocument.Parse(await review.Content.ReadAsStringAsync(ct)).RootElement;
        Assert.Equal(junior.Id, reviewJson.GetProperty("participantId").GetInt32());
        Assert.False(reviewJson.TryGetProperty("email", out _));
        Assert.False(reviewJson.TryGetProperty("guardian", out _));
        var ordinary = await ordinaryEditor.GetFromJsonAsync<ParticipantDto>(url, ct);
        Assert.False(ordinary!.CanOfferJuniorPlace);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinaryEditor.GetAsync(url + "/junior-offer", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ordinaryEditor.PostAsJsonAsync(url + "/junior-offer", new { }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await offerOnly.GetAsync(url + "/junior-offer", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url + "/junior-offer", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync(url + "/fields/adminNote", new { value = "x" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync(url + "/tickets", new { ticketTypeIds = new int[] { } }, ct)).StatusCode);
        // Revocation and repeated page loading must immediately remove the action even from a still-valid token.
        var dedicated = db.RolePrivileges.Where(rp => rp.Privilege.Key == "junior_waitlist_manage" && rp.Role.RolePrivileges.Any(other => other.Privilege.Key == "participant_view"));
        db.RolePrivileges.RemoveRange(dedicated);
        await db.SaveChangesAsync(ct);
        Assert.False((await viewer.GetFromJsonAsync<ParticipantDto>(url, ct))!.CanOfferJuniorPlace);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(url + "/junior-offer", ct)).StatusCode);
    }

    [Fact]
    public async Task ViewPrivilege_CanReadThePersonalInfo_ButNotWrite()
    {
        var editor = await CreateClientWithPrivilegeAsync("participant_edit");
        var viewer = await CreateClientWithPrivilegeAsync("participant_view");
        var ct = TestContext.Current.CancellationToken;
        var created = await (await editor.PostAsJsonAsync("/api/participants", NewParticipant(), ct)).Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);
        var url = $"/api/participants/{created.Id}";

        var list = await viewer.GetAsync("/api/participants", ct);
        var options = await viewer.GetAsync("/api/participants/options", ct);
        var get = await viewer.GetAsync(url, ct);
        var create = await viewer.PostAsJsonAsync("/api/participants", NewParticipant(), ct);
        var update = await viewer.PutAsJsonAsync(url, new UpdateParticipantDto { CategoryId = ParticipantCategory.ParticipantId }, ct);
        var field = await viewer.PutAsJsonAsync($"{url}/fields/adminNote", new { value = "x" }, ct);
        var delete = await viewer.DeleteAsync(url, ct);

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.OK, options.StatusCode);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using (var json = JsonDocument.Parse(await get.Content.ReadAsStringAsync(ct)))
        {
            Assert.False(json.RootElement.GetProperty("canEdit").GetBoolean());
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("details").ValueKind);
            Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("programme").ValueKind);
            Assert.Equal("Adgang", json.RootElement.GetProperty("firstName").GetString());
        }
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, field.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
    }

    [Theory]
    [InlineData("activity_view")]
    [InlineData("activity_edit")]
    public async Task ViewPrivilege_WithActivities_SeesTheActivityBoxes_ButNotTheDetails(string activityPrivilege)
    {
        // The previous system's "Read-only activity" role: the boxes below the notes, read-only (agreed 2026-11-18)
        var editor = await CreateClientWithPrivilegeAsync("participant_edit");
        var viewer = await CreateClientWithPrivilegesAsync("participant_view", activityPrivilege);
        var ct = TestContext.Current.CancellationToken;
        var created = await (await editor.PostAsJsonAsync("/api/participants", NewParticipant(), ct)).Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);

        var start = new DateTime(2027, 3, 25, 10, 0, 0, DateTimeKind.Utc);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.HeroForceShiftParticipants.Add(new HeroForceShiftParticipant
            {
                ParticipantId = created.Id,
                SignedUpAt = start,
                Shift = new HeroForceShift
                {
                    Category = new HeroForceCategory { Name = "Synthetic category" },
                    Title = "Synthetic assigned task",
                    StartTime = start,
                    EndTime = start.AddHours(2),
                    MaxParticipants = 3,
                    UsesTaskStart = true,
                    MeetingPlace = "Hall A",
                },
            });
            await db.SaveChangesAsync(ct);
        }
        var get = await viewer.GetAsync($"/api/participants/{created.Id}", ct);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var json = JsonDocument.Parse(await get.Content.ReadAsStringAsync(ct));
        Assert.False(json.RootElement.GetProperty("canEdit").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("details").ValueKind);
        var programme = json.RootElement.GetProperty("programme");
        Assert.Equal(JsonValueKind.Array, programme.GetProperty("activities").ValueKind);
        Assert.Equal(JsonValueKind.Array, programme.GetProperty("activitySignups").ValueKind);
        var task = Assert.Single(programme.GetProperty("heroTasks").EnumerateArray());
        Assert.Equal("Synthetic assigned task", task.GetProperty("name").GetString());
        Assert.Equal("Hall A", task.GetProperty("meetingPlace").GetString());
        Assert.Equal(start.AddMinutes(-15), task.GetProperty("arrival").GetDateTime());

        using var plainViewer = await CreateClientWithPrivilegeAsync("participant_view");
        var deniedProgramme = await plainViewer.GetAsync($"/api/participants/{created.Id}", ct);
        Assert.Equal(HttpStatusCode.OK, deniedProgramme.StatusCode);
        using var deniedJson = JsonDocument.Parse(await deniedProgramme.Content.ReadAsStringAsync(ct));
        Assert.Equal(JsonValueKind.Null, deniedJson.RootElement.GetProperty("programme").ValueKind);
        Assert.Equal(JsonValueKind.Null, deniedJson.RootElement.GetProperty("details").ValueKind);
        Assert.Equal(JsonValueKind.Array, programme.GetProperty("heroSignups").ValueKind);
    }

    [PostgresFact]
    public async Task IdCards_NeedTheRightToEditParticipants()
    {
        // The previous system shows the IDkort box only to non-Read-only users and the template page to Infonaut and Admin; the
        // photos are personal data
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var factory = new PostgresWebApplicationFactory(database.ConnectionString);
        var helper = new TestHelper(factory);
        using var editor = await helper.CreateClientWithPrivilegeAsync("participant_edit");
        using var viewer = await helper.CreateClientWithPrivilegeAsync(["participant_view", "activity_view"]);
        var created = await (await editor.PostAsJsonAsync("/api/participants", NewParticipant(), ct)).Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);
        var urls = new[]
        {
            "/api/id-card-templates",
            "/api/id-card-templates/categories",
            $"/api/participants/{created.Id}/photo/cropped",
            $"/api/participants/{created.Id}/photo/original",
            $"/api/id-cards?ids={created.Id}",
        };

        foreach (var url in urls)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(url, ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync("/api/id-card-templates", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync($"/api/id-cards?ids={created.Id}", ct)).StatusCode);
        // No photo yet
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync($"/api/participants/{created.Id}/photo/cropped", ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/id-card-templates", new CreateIdCardTemplateDto("X"), ct)).StatusCode);
    }

    [Fact]
    public async Task EditPrivilege_CanCreateChangeAnnulAndDelete()
    {
        var client = await CreateClientWithPrivilegeAsync("participant_edit");
        var ct = TestContext.Current.CancellationToken;

        var createResponse = await client.PostAsJsonAsync("/api/participants", NewParticipant(), ct);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);
        var url = $"/api/participants/{created.Id}";

        var search = await client.PostAsJsonAsync("/api/participants/search", new SearchParticipantsDto(null, ["adminNote", "createdAt", "isAnnulled"]), ct);
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using (var json = JsonDocument.Parse(await search.Content.ReadAsStringAsync(ct)))
        {
            var row = json.RootElement.GetProperty("rows").EnumerateArray().First(r => r.GetProperty("id").GetInt32() == created.Id);
            // Times go out as UTC with a "Z", yes/no as true/false
            Assert.EndsWith("Z", row.GetProperty("values").GetProperty("createdAt").GetString());
            Assert.Equal(JsonValueKind.False, row.GetProperty("values").GetProperty("isAnnulled").ValueKind);
        }

        var get = await client.GetAsync(url, ct);
        using (var json = JsonDocument.Parse(await get.Content.ReadAsStringAsync(ct)))
        {
            Assert.True(json.RootElement.GetProperty("canEdit").GetBoolean());
            Assert.Equal(JsonValueKind.Object, json.RootElement.GetProperty("details").ValueKind);
            Assert.False(json.RootElement.TryGetProperty("smsSignup", out _));
            Assert.False(json.RootElement.GetProperty("details").TryGetProperty("isNoShow", out _));
            // Enums and lists of enums go out by name
            Assert.Equal("Danish", json.RootElement.GetProperty("preferredLanguage").GetString());
            Assert.Equal("Danish", json.RootElement.GetProperty("details").GetProperty("activityLanguages")[0].GetString());
        }

        var update = await client.PutAsJsonAsync(url, new UpdateParticipantDto { CategoryId = ParticipantCategory.ParticipantId, FirstName = "Ændret" }, ct);
        var field = await client.PutAsJsonAsync($"{url}/fields/adminNote", new { value = "Intern note" }, ct);
        var deleteRefused = await client.DeleteAsync(url, ct);
        var annul = await client.PutAsJsonAsync($"{url}/fields/isAnnulled", new { value = true }, ct);
        var delete = await client.DeleteAsync(url, ct);
        var deleted = await client.GetAsync(url, ct);

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(HttpStatusCode.OK, field.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deleteRefused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, annul.StatusCode);
        Assert.Equal(HttpStatusCode.OK, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deleted.StatusCode);
    }

    // The previous system deltager/updateaktivitet: the ParticipantController roles, and in the method Activity-admin, Infonaut or
    // admin. Fastasys asks for both participant_edit and team_assignment_edit.
    [Theory]
    [InlineData("participant_view,team_assignment_edit")]
    [InlineData("participant_edit,activity_edit")]
    [InlineData("team_assignment_edit")]
    [InlineData("participant_edit")]
    [InlineData("activity_edit")]
    public async Task SeatEditor_NeedsBothParticipantEditAndTeamPlacement(string privileges)
    {
        var ct = TestContext.Current.CancellationToken;
        var editor = await CreateClientWithPrivilegeAsync("participant_edit");
        var created = await (await editor.PostAsJsonAsync("/api/participants", NewParticipant(), ct)).Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);
        var client = await CreateClientWithPrivilegesAsync(privileges.Split(','));

        var get = await client.GetAsync($"/api/participants/{created.Id}/seats", ct);
        var update = await client.PutAsJsonAsync($"/api/participants/{created.Id}/seats", new UpdateParticipantSeatsDto([]), ct);

        Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
    }

    // The previous system: every role with ParticipantController/* may change a participant's signup wishes; no activity role is
    // needed (agreed 2026-11-13)
    [PostgresFact]
    public async Task SignupWishes_NeedOnlyTheRightToEditParticipants()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var factory = new PostgresWebApplicationFactory(database.ConnectionString);
        var helper = new TestHelper(factory);
        using var editor = await helper.CreateClientWithPrivilegeAsync("participant_edit");
        using var viewer = await helper.CreateClientWithPrivilegeAsync(["participant_view", "activity_edit"]);
        var created = await (await editor.PostAsJsonAsync("/api/participants", NewParticipant(), ct)).Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);
        var url = $"/api/participants/{created.Id}/signups";

        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await editor.PutAsJsonAsync(url, new UpdateParticipantSignupsDto([]), ct)).StatusCode);
        // The role in the address is bound by name; the participant has no such wish
        Assert.Equal(HttpStatusCode.NotFound, (await editor.DeleteAsync($"{url}/1/GameMaster", ct)).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(url, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync(url, new UpdateParticipantSignupsDto([]), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync($"{url}/1/Player", new UpdateSignupDto(1, RunSeatRole.Player, 1), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PutAsJsonAsync($"{url}/priorities", new SignupPrioritiesDto([1]), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"{url}/1/Player", ct)).StatusCode);
    }

    // "Nyt kodeord" (agreed 2026-12-07): the password logs into the participant's signup and the Fastaval app, so only
    // users who may edit participants may make one
    [Fact]
    public async Task NewPassword_NeedsTheRightToEditParticipants()
    {
        var ct = TestContext.Current.CancellationToken;
        var editor = await CreateClientWithPrivilegeAsync("participant_edit");
        var viewer = await CreateClientWithPrivilegesAsync("participant_view", "activity_edit");
        var created = await (await editor.PostAsJsonAsync("/api/participants", NewParticipant(), ct)).Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);
        var url = $"/api/participants/{created.Id}/password";

        var anonymous = await _factory.CreateClient().PostAsync(url, null, ct);
        var refused = await viewer.PostAsync(url, null, ct);
        var made = await editor.PostAsync(url, null, ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        var password = await made.Content.ReadFromJsonAsync<ParticipantPasswordDto>(ct);
        Assert.Matches("^[1-9][0-9]{5}$", password?.Password);
        // The participant page never shows the password or its hash
        var page = await (await editor.GetAsync($"/api/participants/{created.Id}", ct)).Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain("password", page, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task SeatEditor_IsOpenToUsersWhoMayEditParticipantsAndPlaceTeams()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var factory = new PostgresWebApplicationFactory(database.ConnectionString);
        using var client = await new TestHelper(factory).CreateClientWithPrivilegeAsync(["participant_edit", "team_assignment_edit"]);
        var created = await (await client.PostAsJsonAsync("/api/participants", NewParticipant(), ct)).Content.ReadFromJsonAsync<ParticipantDto>(ct);
        Assert.NotNull(created);

        var get = await client.GetAsync($"/api/participants/{created.Id}/seats", ct);
        var update = await client.PutAsJsonAsync($"/api/participants/{created.Id}/seats", new UpdateParticipantSeatsDto([]), ct);

        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
    }
}
