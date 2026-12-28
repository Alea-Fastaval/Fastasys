using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.ApiService.Modules.Outlets.History;
using Fastasys.Modules.Boardgames.Persistence;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Workflows.Signup;
using Fastasys.ApiService.Modules.Signup.Administration;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Net.Http.Json;
using System.Security.Claims;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// The previous system "Nulstil tilmelding" (AdminController::resetSignups), ported 2026-12-08: only the Admin role, only when
// confirmed, deletes every participant with what belongs to them and every signup submission; the switch and the
// convention's setup are kept.
public class SignupResetTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Url = "/api/management/signup-reset";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class ListLogger : ILogger<SignupResetController>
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

    private Task<HttpClient> ClientAsync(string? privilege, bool admin = false) =>
        new TestHelper(factory).CreateClientAsync(privilege, admin);

    // The previous system showed the page only to admin. The admin's request here isn't confirmed, so nothing in the shared
    // database is deleted.
    [Theory]
    [InlineData(null, false, HttpStatusCode.Unauthorized)]
    [InlineData("signup_form_edit", false, HttpStatusCode.Forbidden)]
    [InlineData("participant_edit", false, HttpStatusCode.Forbidden)]
    [InlineData("unrelated", true, HttpStatusCode.BadRequest)]
    public async Task OnlyTheAdminRoleMayReset(string? privilege, bool admin, HttpStatusCode expected)
    {
        using var client = await ClientAsync(privilege, admin);
        var response = await client.PostAsJsonAsync(Url, new ResetSignupDto { Confirm = false }, Ct);
        Assert.Equal(expected, response.StatusCode);
    }

    private static SignupResetController Controller(FastasysDbContext db, OutletsDbContext outlets, ListLogger logger) =>
        new(new ResetSignupYear(db, new OutletSalesHistory(outlets), ParticipantModuleTestServices.Resolve<IHeroYearResetWrites>(db), new ActivityRunTestServices(db), new ParticipantCoreTestServices(db), new SignupSubmissionTestServices(db)), logger)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")])),
                },
            },
        };

    // Two participants with seats, hero force shifts, a confirmed signup and a shop sale, plus a signup from a new
    // participant, and the signup switched on
    private static async Task SeedAsync(FastasysDbContext db, OutletsDbContext outlets)
    {
        await db.Database.EnsureCreatedAsync(Ct);
        db.Participants.AddRange(
            new Participant
            {
                Id = 1,
                FirstName = "Alma",
                LastName = "Eksempel",
            },
            new Participant
            {
                Id = 2,
                FirstName = "Bo",
                LastName = "Prøve",
            }
        );
        var schedule = new Schedule
        {
            Id = 10,
            Activity = new Activity { Id = 10, Title = "Scenarie" },
            StartTime = new DateTime(2027, 3, 24, 10, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2027, 3, 24, 14, 0, 0, DateTimeKind.Utc),
        };
        var run = new Run
        {
            Id = 20,
            Schedule = schedule,
            Number = 1,
            Room = new Room { Id = 30, Name = "Lokale" },
        };
        db.RunSeats.AddRange(
            new RunSeat
            {
                Run = run,
                SeatNumber = 1,
                ParticipantId = 1,
            },
            new RunSeat
            {
                Run = run,
                SeatNumber = 2,
                ParticipantId = 2,
            }
        );
        var at = new DateTime(2027, 2, 1, 9, 0, 0, DateTimeKind.Utc);
        var shift = new HeroForceShift
        {
            Id = 40,
            Title = "Opvask",
            Category = new HeroForceCategory { Id = 40, Name = "Køkken" },
            StartTime = schedule.StartTime,
            EndTime = schedule.EndTime,
        };
        db.HeroForceShiftParticipants.AddRange(
            new HeroForceShiftParticipant
            {
                Shift = shift,
                ParticipantId = 1,
                SignedUpAt = at,
            },
            new HeroForceShiftParticipant
            {
                Shift = shift,
                ParticipantId = 2,
                SignedUpAt = at,
            }
        );
        db.SignupSubmissions.AddRange(
            new SignupSubmission
            {
                Token = new string('a', SignupSubmission.TokenLength),
                ParticipantId = 1,
                CreatedAt = at,
                ConfirmedAt = at,
            },
            new SignupSubmission { Token = new string('b', SignupSubmission.TokenLength), CreatedAt = at }
        );
        outlets.Sales.Add(
            new Sale
            {
                Id = 50,
                Product = new Product
                {
                    Id = 50,
                    Name = "Kaffe",
                    Outlet = new SalesOutlet { Name = "Kiosk", NormalizedName = "KIOSK" },
                },
                ParticipantId = 2,
                TotalAmount = 10,
            }
        );
        (await db.SignupSettings.SingleAsync(Ct)).IsOpen = true;
        await db.SaveChangesAsync(Ct);
        await outlets.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task NothingIsDeletedWithoutTheConfirmation()
    {
        using var db = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        using var outlets = new OutletsDbContext(new DbContextOptionsBuilder<OutletsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await SeedAsync(db, outlets);
        var logger = new ListLogger();

        var result = await Controller(db, outlets, logger).Reset(new ResetSignupDto { Confirm = false }, Ct);

        Assert.IsType<BadRequestObjectResult>(result.Result);
        Assert.Equal(2, await db.Participants.CountAsync(Ct));
        Assert.Equal(2, await db.SignupSubmissions.CountAsync(Ct));
        Assert.Empty(logger.Messages);
    }

    [Fact]
    public async Task DeletesEveryParticipantAndSubmission_AndKeepsTheSetupAndTheSales()
    {
        using var db = new FastasysDbContext(
            new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options
        );
        using var outlets = new OutletsDbContext(new DbContextOptionsBuilder<OutletsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await SeedAsync(db, outlets);
        var logger = new ListLogger();

        var result = await Controller(db, outlets, logger).Reset(new ResetSignupDto { Confirm = true }, Ct);

        var deleted = Assert.IsType<ResetSignupResultDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(new ResetSignupResultDto(2, 2), deleted);
        Assert.Equal(
            "Signup reset by user 42: 2 participants and 2 signup submissions deleted",
            Assert.Single(logger.Messages)
        );

        Assert.Empty(await db.Participants.ToListAsync(Ct));
        Assert.Empty(await db.RunSeats.ToListAsync(Ct));
        Assert.Empty(await db.HeroForceShiftParticipants.ToListAsync(Ct));
        // Also the signup that never became a participant
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        // The sale stays, without the participant
        var sale = await outlets.Sales.SingleAsync(Ct);
        Assert.Null(sale.ParticipantId);

        // The convention's setup and the switch are kept (R3: the switch isn't touched)
        Assert.True(await db.Runs.AnyAsync(r => r.Id == 20, Ct));
        Assert.True(await db.Schedules.AnyAsync(s => s.Id == 10, Ct));
        Assert.True(await db.HeroForceShifts.AnyAsync(s => s.Id == 40, Ct));
        Assert.True((await db.SignupSettings.SingleAsync(Ct)).IsOpen);

        // The previous system "AUTO_INCREMENT = 1": the next participant is number 1
        Assert.Equal(1, ParticipantRules.LowestFreeId(await db.Participants.Select(p => p.Id).ToListAsync(Ct)));
    }

    // The in-memory database has no cascade delete, so the tables the database empties with the participants are
    // checked on PostgreSQL
    [PostgresFact]
    public async Task OnPostgres_TheCascadeRemovesEverythingThatBelongsToTheParticipants()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using (var db = new FastasysDbContext(database.Options))
        {
            await using var outlets = new OutletsDbContext(database.OutletsOptions);
            await SeedAsync(db, outlets);
            var ticketType = new TicketType { Name = "Indgang - Partout", Kind = TicketKind.Entrance };
            var foodType = new FoodType { Name = "Aftensmad" };
            var serving = new FoodServing
            {
                Date = new DateOnly(2027, 3, 24),
                StartsAt = new TimeOnly(17, 0),
                EndsAt = new TimeOnly(19, 0),
            };
            var meal = new ParticipantFood
            {
                ParticipantId = 1,
                FoodType = foodType,
                Date = new DateTime(2027, 3, 24, 0, 0, 0, DateTimeKind.Utc),
            };
            db.AddRange(
                new ParticipantTicket { ParticipantId = 1, TicketType = ticketType },
                meal,
                new FoodHandout
                {
                    Serving = serving,
                    Order = meal,
                    HandedOutAt = new DateTime(2027, 3, 24, 18, 0, 0, DateTimeKind.Utc),
                },
                new ScheduleSignup
                {
                    ParticipantId = 2,
                    ScheduleId = 10,
                    Role = RunSeatRole.Player,
                    Priority = 1,
                },
                new Payment { ParticipantId = 2, Amount = 100 },
                new ParticipantPhoto
                {
                    ParticipantId = 1,
                    UpdatedAt = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc),
                }
            );
            await db.SaveChangesAsync(Ct);
            await using var boardgames = new BoardgamesDbContext(database.BoardgamesOptions);
            boardgames.BoardgameLoans.Add(new BoardgameLoan
            {
                ParticipantId = 2,
                Boardgame = new Boardgame { Title = "Brætspil" },
            });
            await boardgames.SaveChangesAsync(Ct);
        }

        await using (var db = new FastasysDbContext(database.Options))
        {
            await using var outlets = new OutletsDbContext(database.OutletsOptions);
            var result = await Controller(db, outlets, new ListLogger()).Reset(new ResetSignupDto { Confirm = true }, Ct);
            Assert.IsType<OkObjectResult>(result.Result);
        }

        await using (var db = new FastasysDbContext(database.Options))
        {
            Assert.False(await db.Participants.AnyAsync(Ct));
            Assert.False(await db.RunSeats.AnyAsync(Ct));
            Assert.False(await db.HeroForceShiftParticipants.AnyAsync(Ct));
            Assert.False(await db.SignupSubmissions.AnyAsync(Ct));
            Assert.False(await db.ParticipantTickets.AnyAsync(Ct));
            Assert.False(await db.ParticipantFoods.AnyAsync(Ct));
            Assert.False(await db.FoodHandouts.AnyAsync(Ct));
            Assert.False(await db.ScheduleSignups.AnyAsync(Ct));
            Assert.False(await db.Payments.AnyAsync(Ct));
            Assert.False(await db.ParticipantPhotos.AnyAsync(Ct));
            await using var boardgames = new BoardgamesDbContext(database.BoardgamesOptions);
            Assert.False(await boardgames.BoardgameLoans.AnyAsync(Ct));
            await using var outlets = new OutletsDbContext(database.OutletsOptions);
            var retainedSale = await outlets.Sales.SingleAsync(Ct);
            Assert.Null(retainedSale.ParticipantId);
            Assert.Equal(10, retainedSale.TotalAmount);
            Assert.Equal(1, retainedSale.Quantity);
            var history = Assert.Single(await new OutletSalesHistory(outlets).ReadAsync(Ct));
            Assert.Equal("Kiosk", history.Outlet);
            Assert.Equal("Kaffe", history.Product);
            Assert.Equal(1, history.Quantity);
            Assert.Equal(10, history.Amount);
            // The setup stays
            Assert.True(await db.TicketTypes.AnyAsync(Ct));
            Assert.True(await db.FoodServings.AnyAsync(Ct));
            Assert.True(await boardgames.Boardgames.AnyAsync(Ct));
            Assert.True(await db.Runs.AnyAsync(Ct));
        }
    }
    [PostgresFact]
    public async Task FailureDeletingParticipantsRollsBackSaleDetachment()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using (var db = new FastasysDbContext(database.Options))
        await using (var outlets = new OutletsDbContext(database.OutletsOptions))
        {
            await SeedAsync(db, outlets);
            await db.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION reject_reset() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'test reset failure'; END; $$;
                CREATE TRIGGER reject_reset BEFORE DELETE ON participants
                FOR EACH ROW EXECUTE FUNCTION reject_reset();
                """, Ct);
        }

        await using (var db = new FastasysDbContext(database.Options))
        await using (var outlets = new OutletsDbContext(database.OutletsOptions))
            await Assert.ThrowsAsync<DbUpdateException>(() => new ResetSignupYear(db, new OutletSalesHistory(outlets), ParticipantModuleTestServices.Resolve<IHeroYearResetWrites>(db), new ActivityRunTestServices(db), new ParticipantCoreTestServices(db), new SignupSubmissionTestServices(db)).ExecuteAsync(Ct));

        await using var verification = new FastasysDbContext(database.Options);
        await using var history = new OutletsDbContext(database.OutletsOptions);
        Assert.Equal(2, await verification.Participants.CountAsync(Ct));
        Assert.True(await verification.HeroForceShiftParticipants.AnyAsync(Ct));
        Assert.Equal(2, await verification.SignupSubmissions.CountAsync(Ct));
        Assert.Equal(2, (await history.Sales.SingleAsync(Ct)).ParticipantId);
    }

}
