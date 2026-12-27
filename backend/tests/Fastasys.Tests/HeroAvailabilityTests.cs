using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Domain;
using Fastasys.ApiService.Modules.HeroForce.Availability;
using Fastasys.ApiService.Modules.Participants.Contracts;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// Pins the previous system's "Heltestyrken, Tilmeldinger" (deltagere_gdstilmeldinger) and its edit page
// (deltager/updategdstilmeldinger), ported on 2026-11-26 with the four agreed bug fixes.
public class HeroAvailabilityTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Fastaval 2027: Wednesday 24 to Monday 29 March
    private static readonly ConventionOptions Convention = new()
    {
        Start = new DateOnly(2027, 3, 24),
        End = new DateOnly(2027, 3, 29),
    };

    private static DateOnly Day(int day) => new(2027, 3, day);

    private static FastasysDbContext CreateDbContext()
    {
        var context = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        context.Database.EnsureCreated();
        return context;
    }

    private static ParticipantHeroAvailabilityController Availability(FastasysDbContext db) =>
        new(db, Options.Create(Convention), NullLogger<ParticipantHeroAvailabilityController>.Instance, ParticipantModuleTestServices.Resolve<IParticipantEligibility>(db), ParticipantModuleTestServices.Resolve<IHeroAvailabilityFacts>(db));

    private static T Value<T>(ActionResult<T> result) =>
        Assert.IsAssignableFrom<T>(Assert.IsAssignableFrom<ObjectResult>(result.Result).Value);

    // Participants 1 and 2; the 7 the previous system categories are seeded (1 Forplejning, 2 Service, 5 Brandvagt, ...)
    private static async Task SeedAsync(
        FastasysDbContext db,
        params (int Participant, int Day, HeroPeriod Period, int? Category)[] availability
    )
    {
        foreach (var id in new[] { 1, 2 })
            db.Participants.Add(
                new Participant
                {
                    Id = id,
                    FirstName = "Deltager",
                    LastName = id.ToString(),
                }
            );
        db.ParticipantHeroAvailability.AddRange(
            availability.Select(a => new ParticipantHeroAvailability
            {
                ParticipantId = a.Participant,
                Date = Day(a.Day),
                Period = a.Period,
                CategoryId = a.Category,
            })
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    [Fact]
    public void HoursText_UsesTheStoredPeriodHours()
    {
        Assert.Equal("7-12", HeroPeriodHours.Text(HeroPeriod.Morning));
        Assert.Equal("12-17", HeroPeriodHours.Text(HeroPeriod.Afternoon));
        Assert.Equal("17-24", HeroPeriodHours.Text(HeroPeriod.Evening));
    }

    [Fact]
    public async Task Get_ListsThePeriodsByDayAndTime_AnyCategoryFirst()
    {
        // The previous system's primary key order put "12-17" and "17-24" before "7-12" (fixed 2026-11-26)
        using var db = CreateDbContext();
        await SeedAsync(
            db,
            (1, 25, HeroPeriod.Morning, 1),
            (1, 24, HeroPeriod.Evening, null),
            (1, 24, HeroPeriod.Morning, 5),
            (1, 24, HeroPeriod.Morning, null),
            (1, 24, HeroPeriod.Afternoon, 2),
            (2, 24, HeroPeriod.Morning, null)
        );

        var page = Value(await Availability(db).Get(1, Ct));

        Assert.Equal(
            [
                new HeroAvailabilityDto(null, null, Day(24), HeroPeriod.Morning),
                new HeroAvailabilityDto(5, "Brandvagt", Day(24), HeroPeriod.Morning),
                new HeroAvailabilityDto(2, "Service", Day(24), HeroPeriod.Afternoon),
                new HeroAvailabilityDto(null, null, Day(24), HeroPeriod.Evening),
                new HeroAvailabilityDto(1, "Forplejning", Day(25), HeroPeriod.Morning),
            ],
            page.Availability
        );
        Assert.Equal(
            [
                "Forplejning",
                "Service",
                "Rengøring",
                "Manuelt arbejde",
                "Brandvagt",
                "James (Otto-fest tjener)",
                "Ungdomslounge",
            ],
            page.Categories.Select(c => c.NameDanish)
        );
        Assert.IsType<NotFoundObjectResult>((await Availability(db).Get(99, Ct)).Result);
    }

    [Fact]
    public async Task Update_KeepsAnyCategoryPeriods_AndAPeriodListedTwiceOnce()
    {
        // The previous system dropped the signup's periods for any category on every save (empty("0")), and failed on its primary
        // key after deleting everything when a period was listed twice (fixed 2026-11-26)
        using var db = CreateDbContext();
        await SeedAsync(
            db,
            (1, 24, HeroPeriod.Morning, null),
            (1, 25, HeroPeriod.Evening, 3),
            (2, 24, HeroPeriod.Morning, null)
        );

        var result = await Availability(db)
            .Update(
                1,
                new UpdateParticipantHeroAvailabilityDto([
                    new HeroAvailabilityFieldsDto(null, Day(24), HeroPeriod.Morning),
                    new HeroAvailabilityFieldsDto(5, Day(26), HeroPeriod.Afternoon),
                    new HeroAvailabilityFieldsDto(5, Day(26), HeroPeriod.Afternoon),
                ]), Ct
            );

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(
            [(Day(24), HeroPeriod.Morning, (int?)null), (Day(26), HeroPeriod.Afternoon, 5)],
            db.ParticipantHeroAvailability.AsNoTracking()
                .Where(a => a.ParticipantId == 1)
                .OrderBy(a => a.Date)
                .ToList()
                .Select(a => (a.Date, a.Period, a.CategoryId))
        );
        // The other participant's period is untouched
        Assert.Single(db.ParticipantHeroAvailability.Where(a => a.ParticipantId == 2));
    }

    [Fact]
    public async Task Update_RemovesEverythingForAnEmptyList_AndRefusesAnUnknownParticipant()
    {
        using var db = CreateDbContext();
        await SeedAsync(db, (1, 24, HeroPeriod.Morning, null));

        Assert.IsType<NoContentResult>(
            await Availability(db).Update(1, new UpdateParticipantHeroAvailabilityDto(null), Ct)
        );
        Assert.Empty(db.ParticipantHeroAvailability);
        Assert.IsType<NotFoundObjectResult>(
            await Availability(db).Update(99, new UpdateParticipantHeroAvailabilityDto([]), Ct)
        );
    }

    [Fact]
    public async Task Update_ChangesNothingWhenAPeriodIsInvalid()
    {
        using var db = CreateDbContext();
        await SeedAsync(db, (1, 24, HeroPeriod.Morning, null));

        var result = await Availability(db)
            .Update(
                1,
                new UpdateParticipantHeroAvailabilityDto([
                    new HeroAvailabilityFieldsDto(null, Day(25), HeroPeriod.Morning),
                    new HeroAvailabilityFieldsDto(99, Day(25), HeroPeriod.Morning),
                ]), Ct
            );

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Single(db.ParticipantHeroAvailability);
    }

    [PostgresFact]
    public async Task ExistingAnnulledParticipantCanMaintainAvailabilityWithoutDuplicateOrLostRows()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        var person = new Participant { FirstName = "Synthetic", IsAnnulled = true };
        db.ParticipantHeroAvailability.Add(new ParticipantHeroAvailability { Participant = person, Date = Day(24), Period = HeroPeriod.Morning });
        await db.SaveChangesAsync(Ct);
        var original = await db.ParticipantHeroAvailability.SingleAsync(row => row.ParticipantId == person.Id, Ct);
        var page = Value(await Availability(db).Get(person.Id, Ct));
        var category = page.Categories.First().Id;
        var controller = Availability(db);
        var invalid = await controller.Update(person.Id, new([new(-1, Day(24), HeroPeriod.Afternoon)]), Ct);
        Assert.IsType<BadRequestObjectResult>(invalid);
        Assert.Equal(original.Id, (await db.ParticipantHeroAvailability.AsNoTracking().SingleAsync(row => row.ParticipantId == person.Id, Ct)).Id);
        var morning = new HeroAvailabilityFieldsDto(null, Day(24), HeroPeriod.Morning);
        var afternoon = new HeroAvailabilityFieldsDto(category, Day(24), HeroPeriod.Afternoon);
        Assert.IsType<NoContentResult>(await controller.Update(person.Id, new([morning, morning, afternoon]), Ct));

        await using var verify = new FastasysDbContext(database.Options);
        var stored = await verify.ParticipantHeroAvailability.AsNoTracking().Where(row => row.ParticipantId == person.Id)
            .OrderBy(row => row.Id).ToArrayAsync(Ct);
        Assert.Equal(2, stored.Length);
        Assert.Equal(original.Id, Assert.Single(stored, row => row.CategoryId == null).Id);
        Assert.Equal(HeroPeriod.Afternoon, Assert.Single(stored, row => row.CategoryId == category).Period);
        Assert.Equal(2, (await ParticipantModuleTestServices.Resolve<IHeroAvailabilityFacts>(verify).ReadAsync(person.Id, Ct)).Count);
    }

    [Fact]
    public void Validate_NeedsADayAPartOfTheDayAndAKnownCategory_OnAConventionDay()
    {
        var categories = new HashSet<int> { 1, 2 };
        (bool, string) Check(HeroAvailabilityFieldsDto period, params DateOnly[] current) =>
            HeroAvailabilityRules.Validate([period], categories, Convention.Start, Convention.End, current.ToHashSet());

        Assert.Equal((true, ""), Check(new HeroAvailabilityFieldsDto(null, Day(24), HeroPeriod.Morning)));
        Assert.Equal((true, ""), Check(new HeroAvailabilityFieldsDto(2, Day(29), HeroPeriod.Evening)));
        Assert.False(Check(new HeroAvailabilityFieldsDto(null, null, HeroPeriod.Morning)).Item1);
        Assert.False(Check(new HeroAvailabilityFieldsDto(null, Day(24), null)).Item1);
        Assert.False(Check(new HeroAvailabilityFieldsDto(null, Day(24), (HeroPeriod)9)).Item1);
        Assert.Equal(
            (false, "Unknown hero force category"),
            Check(new HeroAvailabilityFieldsDto(9, Day(24), HeroPeriod.Morning))
        );
        Assert.Equal(
            (false, "A period must be on one of the convention's days"),
            Check(new HeroAvailabilityFieldsDto(null, Day(30), HeroPeriod.Morning))
        );
        // A day the participant has already stays possible, and without the convention's dates nothing is checked
        Assert.Equal((true, ""), Check(new HeroAvailabilityFieldsDto(null, Day(30), HeroPeriod.Morning), Day(30)));
        Assert.Equal(
            (true, ""),
            HeroAvailabilityRules.Validate(
                [new HeroAvailabilityFieldsDto(null, Day(30), HeroPeriod.Morning)],
                categories,
                null, null,
                new HashSet<DateOnly>()
            )
        );
    }

    private async Task<HttpClient> ClientAsync(string? privilege)
    {
        if (privilege == null)
            return factory.CreateClient();
        var username = $"hero-{Guid.NewGuid():N}";
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var role = new Role { Name = username };
        role.RolePrivileges.Add(
            new RolePrivilege
            {
                Privilege = new Privilege { Key = privilege, Name = privilege },
            }
        );
        var user = new User
        {
            Username = username,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("password"),
            IsActive = true,
        };
        user.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var auth = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(new(username, "password"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData("participant_edit", HttpStatusCode.Forbidden)]
    [InlineData("hero_force_edit", HttpStatusCode.Forbidden)]
    [InlineData("hero_force_participant_edit", HttpStatusCode.NotFound)]
    public async Task HeroAvailability_NeedsHeroForceParticipantEdit(string? privilege, HttpStatusCode expected)
    {
        // An unknown participant: 404 once the user may change the availability at all
        using var client = await ClientAsync(privilege);

        Assert.Equal(expected, (await client.GetAsync("/api/participants/987654/hero-availability", Ct)).StatusCode);
        Assert.Equal(
            expected,
            (
                await client.PutAsJsonAsync(
                    "/api/participants/987654/hero-availability",
                    new UpdateParticipantHeroAvailabilityDto([]),
                    Ct
                )
            ).StatusCode
        );
    }
}
