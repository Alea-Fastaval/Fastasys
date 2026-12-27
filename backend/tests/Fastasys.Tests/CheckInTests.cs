using Fastasys.ApiService.Modules.Payments.Contracts;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Payments.Domain;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// The previous system check-in (ParticipantModel::markCheckedin / undoCheckedin, checkin_interface.js, participant.js), ported
// 2026-12-08: the balance settled against the check-in total, the result lines, the refusals, Undo from the stored
// balance, the participant page's Økonomi-note line, and who may do it.
public class CheckInTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // 10:00 Danish time on the convention's first day
    private static readonly DateTimeOffset Now = new(2027, 3, 24, 9, 0, 0, TimeSpan.Zero);

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ListLogger : ILogger<CheckInController>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Messages.Add(formatter(state, exception));
    }

    private const int Partout = 1;
    private const int Sleeping = 2;

    // A participant with a 450 DKK partout ticket, and optionally a free sleeping ticket
    private static async Task<FastasysDbContext> DbAsync(Action<Participant>? change = null, bool sleeps = false)
    {
        var db = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        await db.Database.EnsureCreatedAsync(Ct);
        db.TicketTypes.AddRange(
            new TicketType
            {
                Id = Partout,
                Name = "Indgang - Partout",
                Price = 450,
                Kind = TicketKind.Entrance,
                IsAllConvention = true,
            },
            new TicketType
            {
                Id = Sleeping,
                Name = "Overnatning - Partout",
                Price = 0,
                Kind = TicketKind.Sleeping,
                IsAllConvention = true,
            }
        );
        var participant = new Participant
        {
            Id = 7,
            FirstName = "Alma",
            LastName = "Eksempel",
            AmountPaid = 300,
            IsNoShow = true,
            PaymentNote = "Betalt via bank",
        };
        change?.Invoke(participant);
        db.Participants.Add(participant);
        db.ParticipantTickets.Add(new ParticipantTicket { ParticipantId = 7, TicketTypeId = Partout });
        if (sleeps)
            db.ParticipantTickets.Add(new ParticipantTicket { ParticipantId = 7, TicketTypeId = Sleeping });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return db;
    }

    private static CheckInController Controller(FastasysDbContext db, ListLogger? logger = null, CheckInChangeSpy? changes = null) =>
        new(
            new RecordArrival(
                db,
                Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) }),
                new TestClock(Now),
                ParticipantModuleTestServices.Resolve<IArrivalFacts>(db), ParticipantModuleTestServices.Resolve<IParticipantPaymentWrites>(db),
                changes ?? new CheckInChangeSpy()
            ),
            logger ?? new ListLogger()
        )
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")])),
                },
            },
        };

    private static T Ok<T>(ActionResult<T> result) =>
        Assert.IsType<T>(Assert.IsType<OkObjectResult>(result.Result).Value);

    // The reason code of a refusal ({ message, reason, participantId })
    private static string Reason(IActionResult? result)
    {
        var value = Assert.IsAssignableFrom<ObjectResult>(result).Value!;
        return (string)value.GetType().GetProperty("reason")!.GetValue(value)!;
    }

    private static async Task<Participant> ReloadAsync(FastasysDbContext db)
    {
        db.ChangeTracker.Clear();
        return await db.Participants.SingleAsync(p => p.Id == 7, Ct);
    }

    [Fact]
    public async Task ParticipantWhoOwes_PaysTheDifference_AndIsCheckedIn()
    {
        using var db = await DbAsync();
        var logger = new ListLogger();

        var result = Ok(await Controller(db, logger).CheckIn(new CheckInInputDto("7"), Ct));

        // "Alma Eksempel (ID: 7) er nu tjekket ind" and "Deltageren skylder at betale 150 kr."
        Assert.Equal(new CheckInResultDto(7, "Alma Eksempel", 150, false, false), result);
        var participant = await ReloadAsync(db);
        Assert.Equal(Now.UtcDateTime, participant.CheckedInAt);
        Assert.True(participant.IsNoShow); // The historical flag is untouched.
        Assert.Equal(150, participant.CheckInBalance);
        Assert.Equal(450, participant.AmountPaid);
        // The desk writes no note
        Assert.Equal("Betalt via bank", participant.PaymentNote);
        Assert.Equal("Participant 7 checked in by user 42", Assert.Single(logger.Messages));
    }

    [Fact]
    public async Task ParticipantWhoPaidTooMuch_GetsTheDifferenceBack()
    {
        using var db = await DbAsync(p => p.AmountPaid = 600);

        var result = Ok(await Controller(db).CheckIn(new CheckInInputDto("7"), Ct));

        // "Deltageren skal have 150 kr. tilbage."
        Assert.Equal(-150, result.Balance);
        var participant = await ReloadAsync(db);
        Assert.Equal(-150, participant.CheckInBalance);
        Assert.Equal(450, participant.AmountPaid);
    }

    [Fact]
    public async Task ParticipantWhoPaidTheTotal_HasABalanceOfZero()
    {
        using var db = await DbAsync(p => p.AmountPaid = 450);

        Assert.Equal(0, Ok(await Controller(db).CheckIn(new CheckInInputDto("7"), Ct)).Balance);
        var participant = await ReloadAsync(db);
        Assert.Equal(0, participant.CheckInBalance);
        Assert.Equal(450, participant.AmountPaid);
    }

    [Fact]
    public async Task TheResultSaysWhoSleepsAtFastavalAndWhoIsUnder18()
    {
        // 17 on the convention's first day
        using var db = await DbAsync(p => p.BirthDate = new DateOnly(2009, 3, 25), sleeps: true);

        var result = Ok(await Controller(db).CheckIn(new CheckInInputDto("7"), Ct));

        Assert.True(result.SleepsOnPremises);
        Assert.True(result.IsUnder18);
    }

    [Fact]
    public async Task TheNameIsTheChosenName()
    {
        using var db = await DbAsync(p => p.Nickname = "Alfa");

        Assert.Equal("Alfa", Ok(await Controller(db).CheckIn(new CheckInInputDto("7"), Ct)).Name);
    }

    [Fact]
    public async Task RefusesAParticipantWhoIsAlreadyCheckedIn_AndChangesNothing()
    {
        var earlier = new DateTime(2027, 3, 24, 8, 0, 0, DateTimeKind.Utc);
        using var db = await DbAsync(p =>
        {
            p.CheckedInAt = earlier;
            p.CheckInBalance = 0;
        });
        var logger = new ListLogger();

        var result = await Controller(db, logger).CheckIn(new CheckInInputDto("7"), Ct);

        // "Fejl: deltageren (ID: 7) er allerede tjekket ind."
        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal("alreadyCheckedIn", Reason(result.Result));
        var participant = await ReloadAsync(db);
        Assert.Equal(earlier, participant.CheckedInAt);
        Assert.Equal(300, participant.AmountPaid);
        Assert.Empty(logger.Messages);
    }

    // The previous system checked annulled participants in; refused since 2026-12-08
    [Fact]
    public async Task RefusesAnAnnulledParticipant()
    {
        using var db = await DbAsync(p => p.IsAnnulled = true);

        var result = await Controller(db).CheckIn(new CheckInInputDto("7"), Ct);

        Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal("annulled", Reason(result.Result));
        Assert.Null((await ReloadAsync(db)).CheckedInAt);
    }

    [Theory]
    // The previous system: "bruger id mangler" (PHP's empty(): "0" too)
    [InlineData(null, "noInput")]
    [InlineData("", "noInput")]
    [InlineData("0", "noInput")]
    // The previous system: "ingen bruger med det id"
    [InlineData("8", "notFound")]
    [InlineData("abc", "notFound")]
    [InlineData("-7", "notFound")]
    public async Task RefusesAMissingOrUnknownId(string? input, string reason)
    {
        using var db = await DbAsync();

        var result = await Controller(db).CheckIn(new CheckInInputDto(input), Ct);

        Assert.Equal(reason, Reason(result.Result));
        Assert.Null((await ReloadAsync(db)).CheckedInAt);
    }

    [Fact]
    public async Task ChecksInByTheBadgesBarcode()
    {
        using var db = await DbAsync();
        // This year's badge: the year, the id and a check digit
        var badge = ParticipantBadge.Ean8ForParticipant(7, 2027);

        Assert.Equal(7, Ok(await Controller(db).CheckIn(new CheckInInputDto(badge), Ct)).ParticipantId);

        // Last year's badge holds another number (its first seven digits), so nobody has it
        db.ChangeTracker.Clear();
        var old = await Controller(db).CheckIn(new CheckInInputDto(ParticipantBadge.Ean8ForParticipant(7, 2026)), Ct);
        Assert.Equal("notFound", Reason(old.Result));
    }

    [Fact]
    public async Task Undo_RestoresWhatWasPaidBefore_FromTheStoredBalance()
    {
        using var db = await DbAsync();
        var logger = new ListLogger();
        Ok(await Controller(db, logger).CheckIn(new CheckInInputDto("7"), Ct));
        db.ChangeTracker.Clear();

        var undone = Ok(await Controller(db, logger).Undo(new CheckInInputDto("7"), Ct));

        // "Alma Eksempel (ID: 7) er nu markeret ikke-tjekket-ind"
        Assert.Equal(new CheckInUndoResultDto(7, "Alma Eksempel"), undone);
        var participant = await ReloadAsync(db);
        Assert.Null(participant.CheckedInAt);
        Assert.Null(participant.CheckInBalance);
        Assert.Equal(300, participant.AmountPaid);
        Assert.True(participant.IsNoShow); // The historical flag is untouched.
        Assert.Equal("Participant 7 marked not checked in by user 42", logger.Messages[^1]);
    }

    // The previous system's browser sent previously_paid only when a difference was settled, so a balance of 0 stays 0
    [Fact]
    public async Task Undo_KeepsABalanceOfZero()
    {
        using var db = await DbAsync(p => p.AmountPaid = 450);
        Ok(await Controller(db).CheckIn(new CheckInInputDto("7"), Ct));
        db.ChangeTracker.Clear();

        Ok(await Controller(db).Undo(new CheckInInputDto("7"), Ct));

        var participant = await ReloadAsync(db);
        Assert.Null(participant.CheckedInAt);
        Assert.Equal(0, participant.CheckInBalance);
        Assert.Equal(450, participant.AmountPaid);
    }

    // The previous system's "er ikke tjekket ind" check never fires on PHP 8, so the undo succeeds; kept
    [Fact]
    public async Task Undo_OfAParticipantWhoIsNotCheckedIn_ChangesNothing()
    {
        using var db = await DbAsync();
        var changes = new CheckInChangeSpy();

        Ok(await Controller(db, changes: changes).Undo(new CheckInInputDto("7"), Ct));
        Assert.Equal(0, changes.Notifications);

        var participant = await ReloadAsync(db);
        Assert.Null(participant.CheckedInAt);
        Assert.Null(participant.CheckInBalance);
        Assert.Equal(300, participant.AmountPaid);
    }

    [Fact]
    public async Task ParticipantPage_MarkPaid_AddsTheNoteLine_InTheSameSave()
    {
        using var db = await DbAsync();

        var result = Ok(
            await Controller(db).CheckInParticipant(7, new ParticipantCheckInDto { AddPaymentNote = true }, Ct)
        );

        Assert.Equal(150, result.Balance);
        var participant = await ReloadAsync(db);
        Assert.Equal("Betalt via bank\nDeltageren har betalt 150 ved checkin 2027-03-24", participant.PaymentNote);
        Assert.Equal(450, participant.AmountPaid);
        Assert.NotNull(participant.CheckedInAt);
    }

    [Fact]
    public async Task ParticipantPage_NoteLine_ForARefund_AndAnEmptyNote()
    {
        using var db = await DbAsync(p =>
        {
            p.AmountPaid = 600;
            p.PaymentNote = "";
        });

        Ok(await Controller(db).CheckInParticipant(7, new ParticipantCheckInDto { AddPaymentNote = true }, Ct));

        // The previous system wrote the negative number, after a line break also in an empty note
        Assert.Equal("\nDeltageren har betalt -150 ved checkin 2027-03-24", (await ReloadAsync(db)).PaymentNote);
    }

    [Fact]
    public async Task ParticipantPage_NoNoteWithoutADifference_OrWithoutMarkPaid()
    {
        using (var db = await DbAsync(p => p.AmountPaid = 450))
        {
            Ok(await Controller(db).CheckInParticipant(7, new ParticipantCheckInDto { AddPaymentNote = true }, Ct));
            Assert.Equal("Betalt via bank", (await ReloadAsync(db)).PaymentNote);
        }

        using (var db = await DbAsync())
        {
            Ok(await Controller(db).CheckInParticipant(7, new ParticipantCheckInDto(), Ct));
            var participant = await ReloadAsync(db);
            Assert.Equal("Betalt via bank", participant.PaymentNote);
            Assert.Equal(150, participant.CheckInBalance);
        }
    }

    [Fact]
    public async Task ParticipantPage_RefusesLikeTheDesk()
    {
        using var db = await DbAsync(p => p.IsAnnulled = true);
        var controller = Controller(db);

        Assert.Equal("annulled", Reason((await controller.CheckInParticipant(7, new(), Ct)).Result));
        Assert.Equal("notFound", Reason((await controller.CheckInParticipant(8, new(), Ct)).Result));
    }

    [Theory]
    // The previous system stored both in whole-krone columns; MySQL rounds half away from zero
    [InlineData(300, 450.5, 451, 151)]
    [InlineData(300, 450.49, 450, 150)]
    [InlineData(451, 450.5, 451, 0)]
    public void Settle_RoundsATotalWithØre(int paid, double total, int expectedPaid, int expectedBalance)
    {
        var result = ArrivalSettlement.Settle(paid, (decimal)total);
        Assert.Equal(expectedPaid, result.Total);
        Assert.Equal(expectedBalance, result.Balance);
    }

    // The previous system: Infonaut and Admin. Here participant editors and checkin_edit (given to Infonaut), agreed 2026-12-08.
    // The requests use an id nobody has, so nothing in the shared database changes.
    [Theory]
    [InlineData(null, false, HttpStatusCode.Unauthorized)]
    [InlineData("participant_view", false, HttpStatusCode.Forbidden)]
    [InlineData("wear_distribute_edit", false, HttpStatusCode.Forbidden)]
    [InlineData("participant_edit", false, HttpStatusCode.NotFound)]
    [InlineData("checkin_edit", false, HttpStatusCode.NotFound)]
    [InlineData("unrelated", true, HttpStatusCode.NotFound)]
    public async Task OnlyParticipantEditorsAndCheckInStaffMayCheckIn(
        string? privilege,
        bool admin,
        HttpStatusCode expected
    )
    {
        using var client = await ClientAsync(privilege, admin);

        Assert.Equal(
            expected,
            (await client.PostAsJsonAsync("/api/check-in", new CheckInInputDto("999999"), Ct)).StatusCode
        );
        Assert.Equal(
            expected,
            (await client.PostAsJsonAsync("/api/check-in/undo", new CheckInInputDto("999999"), Ct)).StatusCode
        );
        Assert.Equal(
            expected,
            (
                await client.PostAsJsonAsync("/api/participants/999999/check-in", new ParticipantCheckInDto(), Ct)
            ).StatusCode
        );
    }

    private async Task<HttpClient> ClientAsync(string? privilege, bool admin = false)
    {
        if (privilege == null)
            return factory.CreateClient();
        var username = $"check-in-{Guid.NewGuid():N}";
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var role = new Role { Name = admin ? "Admin" : username };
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
}
