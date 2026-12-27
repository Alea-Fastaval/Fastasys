using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Lodging.Contracts;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Security;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fastasys.Tests;

public sealed class ParticipantLodgingSearchTests(TestWebApplicationFactory factory)
    : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly DateOnly Wednesday = new(2027, 3, 24);
    private static readonly DateOnly Thursday = Wednesday.AddDays(1);
    private static readonly DateOnly Sunday = Wednesday.AddDays(4);
    private const string Search = "/api/participants/search";
    private const string Options = "/api/participants/options";
    private const string TestPassword = "synthetic-lodging-password";

    [PostgresFact]
    public async Task AssignedHallAndNightCombineWithSearchCriteriaWithoutRevealingLodgingToOtherViewers()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using (var setup = new FastasysDbContext(database.Options))
            await setup.Database.MigrateAsync(Ct);

        await using var host = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DbContextOptions<FastasysDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<FastasysDbContext>>();
                services.AddDbContext<FastasysDbContext>(options =>
                    options.UseNpgsql(
                        database.Options.Extensions.OfType<RelationalOptionsExtension>().Single().ConnectionString
                    )
                );
                services.PostConfigure<ConventionOptions>(options =>
                {
                    options.Start = Wednesday;
                    options.End = Sunday;
                });
            })
        );

        int hallId;
        int otherHallId;
        int nonHallId;
        int viewerId;
        int plannerId;
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var hall = new Room
            {
                Name = "Synthetic Hall 1",
                AllowsSleeping = true,
                SleepingCapacity = 5,
            };
            var otherHall = new Room { Name = "Synthetic former hall" };
            var nonHall = new Room { Name = "Synthetic unassigned room" };
            db.AddRange(hall, otherHall, nonHall);

            db.AddRange(
                new Participant
                {
                    Id = 101,
                    FirstName = "Checked in",
                    CheckedInAt = DateTime.UtcNow,
                },
                new Participant { Id = 102, FirstName = "Not checked in" },
                new Participant
                {
                    Id = 103,
                    FirstName = "Other room",
                    CheckedInAt = DateTime.UtcNow,
                },
                new Participant
                {
                    Id = 104,
                    FirstName = "Preference only",
                    SleepingAreas = [SleepingArea.Regular],
                },
                new Participant { Id = 105, FirstName = "Prior edition" },
                new Participant
                {
                    Id = 106,
                    FirstName = "Annulled",
                    IsAnnulled = true,
                }
            );
            var viewer = Staff(db, "synthetic-lodging-viewer", "participant_view");
            var planner = Staff(db, "synthetic-lodging-planner", "participant_view", "lodging_view");
            Staff(db, "synthetic-lodging-editor", "participant_view", "lodging_edit");
            Staff(db, "synthetic-lodging-only", "lodging_view");
            Staff(db, "synthetic-lodging-admin");
            await db.SaveChangesAsync(Ct);

            hallId = hall.Id;
            otherHallId = otherHall.Id;
            nonHallId = nonHall.Id;
            viewerId = viewer.Id;
            plannerId = planner.Id;

            db.AddRange(
                new LodgingAssignment
                {
                    ParticipantId = 101,
                    RoomId = hallId,
                    Date = Wednesday,
                },
                new LodgingAssignment
                {
                    ParticipantId = 101,
                    RoomId = hallId,
                    Date = Thursday,
                },
                new LodgingAssignment
                {
                    ParticipantId = 102,
                    RoomId = hallId,
                    Date = Thursday,
                },
                new LodgingAssignment
                {
                    ParticipantId = 103,
                    RoomId = otherHallId,
                    Date = Wednesday,
                },
                new LodgingAssignment { ParticipantId = 104, Date = Wednesday },
                new LodgingAssignment
                {
                    ParticipantId = 105,
                    RoomId = hallId,
                    Date = Wednesday.AddYears(-1),
                },
                new LodgingAssignment
                {
                    ParticipantId = 106,
                    RoomId = hallId,
                    Date = Wednesday,
                }
            );
            await db.SaveChangesAsync(Ct);
        }

        using var visitor = host.CreateClient();
        using var viewerClient = await SignIn(host, "synthetic-lodging-viewer");
        using var planClient = await SignIn(host, "synthetic-lodging-planner");
        using var editorClient = await SignIn(host, "synthetic-lodging-editor");
        using var lodgingOnly = await SignIn(host, "synthetic-lodging-only");
        using var admin = await SignIn(host, "synthetic-lodging-admin");

        var criterion = new ParticipantCriteria { Lodging = new LodgingSearchCriterion(hallId, Wednesday) };
        var firstStep = new ParticipantSearchStepDto(null, criterion);
        var request = new SearchParticipantsDto([firstStep], []);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.PostAsJsonAsync(Search, request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lodgingOnly.PostAsJsonAsync(Search, request, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lodgingOnly.GetAsync(Options, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.PostAsJsonAsync(Search, request, Ct)).StatusCode);
        var savedSearch = request with
        {
            Steps =
            [
                new ParticipantSearchStepDto(null, new ParticipantCriteria()),
                firstStep with
                {
                    Combination = SearchCombination.Intersection,
                },
            ],
        };
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await viewerClient.PostAsJsonAsync(Search, savedSearch, Ct)).StatusCode
        );

        using var viewerOptions = await viewerClient.GetAsync(Options, Ct);
        viewerOptions.EnsureSuccessStatusCode();
        Assert.Null((await viewerOptions.Content.ReadFromJsonAsync<ParticipantOptionsDto>(Ct))!.Lodging);
        using var plannerOptions = await planClient.GetAsync(Options, Ct);
        plannerOptions.EnsureSuccessStatusCode();
        Assert.True(plannerOptions.Headers.CacheControl?.NoStore);
        var choices = (await plannerOptions.Content.ReadFromJsonAsync<ParticipantOptionsDto>(Ct))!.Lodging;
        Assert.NotNull(choices);
        Assert.Equal(new[] { hallId, otherHallId }, choices.Rooms.Select(room => room.Id).Order());
        Assert.DoesNotContain(choices.Rooms, room => room.Id == nonHallId);
        Assert.Equal(new[] { Wednesday, Thursday, Thursday.AddDays(1), Thursday.AddDays(2) }, choices.Nights);

        Assert.Equal(new[] { 101, 106 }, await Ids(planClient, firstStep));
        Assert.Equal(new[] { 101, 106 }, await Ids(editorClient, firstStep));
        Assert.Equal(
            new[] { 101 },
            await Ids(planClient, firstStep with { Criteria = criterion with { IsCheckedIn = true } })
        );
        Assert.Equal(
            new[] { 101 },
            await Ids(planClient, firstStep with { Criteria = criterion with { IsAnnulled = false } })
        );
        Assert.Equal(
            new[] { 101, 103, 106 },
            await Ids(
                planClient,
                firstStep with
                {
                    Criteria = criterion with { IsCheckedIn = true },
                    Logic = SearchLogic.Or,
                }
            )
        );
        Assert.Equal(
            new[] { 101, 102, 106 },
            await Ids(
                planClient,
                firstStep with
                {
                    Criteria = criterion with { Lodging = new LodgingSearchCriterion(hallId) },
                }
            )
        );
        Assert.Equal(
            new[] { 102 },
            await Ids(
                planClient,
                firstStep with
                {
                    Criteria = criterion with
                    {
                        Lodging = new LodgingSearchCriterion(hallId, Thursday),
                        IsCheckedIn = false,
                    },
                }
            )
        );
        Assert.Empty(
            await Ids(
                planClient,
                firstStep with
                {
                    Criteria = criterion with { Lodging = new LodgingSearchCriterion(hallId, Wednesday.AddYears(-1)) },
                }
            )
        );
        Assert.Equal(
            new[] { 101 },
            await Ids(
                planClient,
                firstStep,
                new ParticipantSearchStepDto(
                    null,
                    new ParticipantCriteria { IsCheckedIn = true },
                    SearchLogic.And,
                    SearchCombination.Intersection
                )
            )
        );
        Assert.Equal(
            new[] { 103 },
            await Ids(
                planClient,
                firstStep with
                {
                    Criteria = criterion with { Lodging = new LodgingSearchCriterion(otherHallId, Wednesday) },
                }
            )
        );

        admin.DefaultRequestHeaders.Add(AccessPreview.Header, await Preview(admin, viewerId));
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(Search, request, Ct)).StatusCode);
        Assert.Null((await admin.GetFromJsonAsync<ParticipantOptionsDto>(Options, Ct))!.Lodging);
        admin.DefaultRequestHeaders.Remove(AccessPreview.Header);
        admin.DefaultRequestHeaders.Add(AccessPreview.Header, await Preview(admin, plannerId));
        Assert.Equal(new[] { 101, 106 }, await Ids(admin, firstStep));
        Assert.NotNull((await admin.GetFromJsonAsync<ParticipantOptionsDto>(Options, Ct))!.Lodging);
    }

    private static User Staff(FastasysDbContext db, string name, params string[] privileges)
    {
        var role =
            name == "synthetic-lodging-admin"
                ? db.Roles.FirstOrDefault(x => x.Name == "Admin") ?? new Role { Name = "Admin" }
                : new Role { Name = name };
        foreach (var key in privileges)
        {
            var privilege = db.Privileges.Local.FirstOrDefault(x => x.Key == key)
                ?? db.Privileges.FirstOrDefault(x => x.Key == key)
                ?? new Privilege { Name = key, Key = key };
            role.RolePrivileges.Add(new RolePrivilege { Privilege = privilege });
        }
        var user = new User
        {
            Username = name,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(TestPassword),
            Email = name + "@example.invalid",
        };
        user.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(user);
        return user;
    }

    private static async Task<HttpClient> SignIn(WebApplicationFactory<Program> host, string username)
    {
        using var scope = host.Services.CreateScope();
        var login = await scope
            .ServiceProvider.GetRequiredService<IAuthService>()
            .LoginAsync(new(username, TestPassword));
        Assert.NotNull(login);
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return client;
    }

    private static async Task<string> Preview(HttpClient admin, int target)
    {
        using var start = await admin.PostAsJsonAsync($"/api/admin/access-preview/{target}", new { }, Ct);
        start.EnsureSuccessStatusCode();
        var ticket = (await start.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("ticket").GetString();
        Assert.False(string.IsNullOrEmpty(ticket));
        return ticket;
    }

    private static async Task<int[]> Ids(HttpClient client, params ParticipantSearchStepDto[] steps)
    {
        using var response = await client.PostAsJsonAsync(Search, new SearchParticipantsDto(steps, []), Ct);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ParticipantSearchResultDto>(Ct);
        Assert.NotNull(result);
        return result.Rows.Select(row => row.Id).ToArray();
    }
}
