using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Signup.Confirmation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

// Synthetic 2027 ticket prices and representative catalog entries, not a production data export.
// This crosses real owned module writes, price quote, explicit review, confirmation and authenticated reload.
public sealed class SignupParticipantProfilesPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private const string Adult = "1986-04-24";
    private const string Youth = "2008-07-14";
    private const string Child = "2014-11-09";
    private static readonly DateOnly Wednesday = new(2027, 3, 24);
    private static readonly ConventionOptions Convention = new()
    {
        Start = Wednesday,
        End = Wednesday.AddDays(5),
        SignupStart = new DateOnly(2027, 2, 1),
        SignupEnd = new DateOnly(2027, 2, 26),
    };
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);
    }

    [PostgresTheory]
    [InlineData("Deltager", Adult, false, "all", false, false, false, false, false, 475, new[] { 1 }, "da")]
    [InlineData("Deltager", Youth, false, "all", false, false, false, false, false, 350, new[] { 5 }, "en")]
    [InlineData("Deltager", Adult, true, "all", false, false, false, false, false, 450, new[] { 2, 8 }, "en")]
    [InlineData("Deltager", Youth, true, "all", false, false, false, false, false, 325, new[] { 6, 8 }, "da")]
    [InlineData("Arrangør", Adult, true, "all", true, false, false, false, false, 375, new[] { 3, 8, 11 }, "da")]
    [InlineData("Arrangør", Youth, true, "all", false, false, false, false, false, 200, new[] { 7, 8 }, "en")]
    [InlineData("Deltager", Adult, false, "all", true, false, true, false, false, 925, new[] { 1, 10, 14 }, "da")]
    [InlineData("Deltager", Adult, false, "all", true, true, false, false, false, 975, new[] { 1, 12 }, "en")]
    [InlineData("Deltager", Child, false, "all", true, true, false, false, false, 0, new[] { 4, 13 }, "da")]
    [InlineData("Deltager", Adult, false, "saturday", true, false, false, false, false, 275, new[] { 9, 15 }, "en")]
    [InlineData("Forælder", Adult, false, "none", false, false, false, false, false, 25, new[] { 16 }, "da")]
    [InlineData("Juniordeltager", Child, false, "none", false, false, false, false, false, 250, new[] { 17 }, "en")]
    [InlineData("Juniordeltager", Child, false, "all", true, true, false, false, false, 250, new[] { 4, 13, 17 }, "da")]
    [InlineData("Juniordeltager", Child, false, "all", false, false, false, false, false, 250, new[] { 4, 17 }, "en")]
    [InlineData("Juniordeltager", Child, false, "none", false, false, false, true, false, 0, new[] { 18 }, "en")]
    [InlineData("Deltager", Adult, false, "all", false, false, false, false, true, 760, new[] { 1 }, "en")]
    [InlineData("Arrangør", Adult, true, "all", false, false, false, false, true, 510, new[] { 3, 8 }, "da")]
    [InlineData("Juniordeltager", Child, false, "all", true, true, false, false, true, 535, new[] { 4, 13, 17 }, "en")]
    public async Task ProfileHasConsistentPriceTicketsAndWishesThroughConfirmationAndReload(string category, string birthDate,
        bool alea, string entrance, bool sleeping, bool family, bool mattress, bool reserve, bool extras, int expected, int[] ticketIds, string lang)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await Setup(db, reserve ? 60 : 0);
        var participantCategory = category switch
        {
            "Arrangør" => ParticipantCategory.OrganizerId,
            "Juniordeltager" => ParticipantCategory.JuniorId,
            "Forælder" => ParticipantCategory.ParentId,
            _ => ParticipantCategory.ParticipantId,
        };
        var signup = Draft(category, birthDate, alea, entrance, sleeping, family, mattress, extras);
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
        var (quoteStatus, quote) = Result(await controller.Quote(new SignupQuoteRequestDto(signup, lang, null), Ct));
        Assert.Equal(200, quoteStatus);
        Assert.Equal(expected, quote.Total);
        Assert.Equal(0, quote.Paid);
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        var existing = await db.Participants.CountAsync(Ct);
        var (submitStatus, review) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = lang }, Ct));
        Assert.True(submitStatus == 200, review.Result.Errors.ToJsonString());
        Assert.Equal(expected, review.Result.Total);
        var expectedAdmission = category == "Juniordeltager" ? reserve ? "reserve" : "accepted" : null;
        Assert.Equal(expectedAdmission, review.Result.JuniorAdmission);
        Assert.NotNull(review.Token);
        Assert.Equal(existing, await db.Participants.CountAsync(Ct));
        var (confirmedStatus, confirmed) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token }, Ct));
        Assert.True(confirmedStatus == 200, confirmed.Result.Errors.ToJsonString());
        Assert.Equal(expected, confirmed.Result.Total);
        Assert.Equal(expectedAdmission, confirmed.Result.JuniorAdmission);
        Assert.Equal(0, confirmed.Result.Paid);
        Assert.NotNull(confirmed.Info);
        Assert.Equal(existing + 1, await db.Participants.CountAsync(Ct));
        var id = confirmed.Info.Id!.Value;
        var saved = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        Assert.Equal(participantCategory, saved.CategoryId);
        Assert.Equal(expected, saved.OriginalPrice);
        Assert.Equal(ticketIds.Order(), await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id)
            .Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
        if (category == "Arrangør")
        {
            var area = OrganizerAreaFor(birthDate, extras);
            Assert.Equal(area, saved.OrganizerAreaId);
            Assert.Equal(area is 1 or 2, saved.IsAuthorOrDesigner);
        }
        if (category == "Juniordeltager")
        {
            Assert.Contains("guardian@example.invalid", saved.JuniorContact);
            Assert.Equal(entrance == "none" ? 4 : extras ? 7 : 5, await db.ScheduleSignups.CountAsync(s => s.ParticipantId == id, Ct));
            Assert.Equal(extras ? 2 : 1, await db.ParticipantWearOrders.CountAsync(w => w.ParticipantId == id, Ct));
        }
        else
        {
            Assert.Equal(category == "Forælder" ? 0 : extras ? 3 : 1, await db.ScheduleSignups.CountAsync(s => s.ParticipantId == id, Ct));
        }
        if (extras)
        {
            Assert.Equal(1, await db.ParticipantFoods.CountAsync(f => f.ParticipantId == id, Ct));
            var order = await db.ParticipantWearOrders.AsNoTracking().Include(w => w.Attributes)
                .SingleAsync(w => w.ParticipantId == id && w.WearPriceId != 1, Ct);
            Assert.Equal(1, order.Amount);
            Assert.Equal(20, Assert.Single(order.Attributes).AttributeId);
        }
        var (loadStatus, loaded) = Result(await controller.Load(new SignupLoadRequestDto { Id = id, Password = confirmed.Info.Password }, Ct));
        Assert.Equal(200, loadStatus);
        Assert.Equal(id, loaded.Id);
        Assert.Equal(category, (string?)loaded.Signup["participant"]);
        Assert.Equal("synthetic@example.invalid", (string?)loaded.Signup["email"]);
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        // Independent of the actual provider/mail stack: the same token cannot create a second registration.
        var (repeatStatus, _) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token }, Ct));
        Assert.NotEqual(200, repeatStatus);
        Assert.Equal(existing + 1, await db.Participants.CountAsync(Ct));
        if (reserve)
        {
            // Withdrawal of earlier registrations alone is not an explicit offer to a waitlisted participant.
            await db.Participants.Where(p => p.Id != id).ExecuteUpdateAsync(setters => setters.SetProperty(p => p.IsAnnulled, true), Ct);
            signup["practical"]!["fornavn"] = "Edited synthetic reserve";
            var (editStatus, editReview) = Result(await controller.Submit(new SignupSubmitRequestDto
            { Signup = signup, Language = lang, Info = confirmed.Info }, Ct));
            Assert.True(editStatus == 200, editReview.Result.Errors.ToJsonString());
            Assert.Equal(0, editReview.Result.Total);
            var (editConfirmStatus, editConfirmation) = Result(await controller.Confirm(new SignupConfirmRequestDto
            { Token = editReview.Token, Info = confirmed.Info }, Ct));
            Assert.Equal(200, editConfirmStatus);
            Assert.Equal(0, editConfirmation.Result.Total);
            Assert.Equal(18, await db.ParticipantTickets.Where(t => t.ParticipantId == id).Select(t => t.TicketTypeId).SingleAsync(Ct));
            Assert.Empty(await db.Payments.ToListAsync(Ct));
        }
    }


    private sealed class BeforeJuniorClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 2, 3, 12, 0, 0, TimeSpan.Zero);
    }

    [PostgresTheory]
    [InlineData(false, "none")]
    [InlineData(true, "none")]
    [InlineData(false, "paid")]
    [InlineData(false, "provider_pending")]
    [InlineData(false, "bank")]
    [InlineData(false, "checkout_job")]
    [InlineData(false, "finance_lock")]
    [InlineData(false, "assigned")]
    [InlineData(false, "ordinary_wish")]
    [InlineData(false, "food")]
    [InlineData(false, "issued")]
    public async Task OrdinaryChildCanConvertSameRegistrationWhenJuniorOpens(bool restOfFestival, string financeState)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await Setup(db, 0);
        var guard = new SignupPasswordGuard(Options.Create(new SignupClientOptions()));
        var before = SignupModuleTestServices.Create(db, Options.Create(Convention), new BeforeJuniorClock(), guard);
        var ordinary = Draft("Deltager", Child, false, "all", true, true, false, false);
        ordinary.Remove("activity");
        if (financeState == "issued")
            ordinary["wear"] = new JsonObject { ["wear_orders"] = new JsonArray(new JsonObject { ["wear_id"] = 2, ["amount"] = 1, ["attributes"] = new JsonArray(20) }) };
        var (submitStatus, ordinaryReview) = Result(await before.Submit(new SignupSubmitRequestDto
        { Signup = ordinary, Language = "da" }, Ct));
        Assert.True(submitStatus == 200, ordinaryReview.Result.Errors.ToJsonString());
        var (confirmedStatus, confirmed) = Result(await before.Confirm(new SignupConfirmRequestDto { Token = ordinaryReview.Token }, Ct));
        Assert.Equal(200, confirmedStatus);
        var id = confirmed.Info!.Id!.Value;
        Assert.Equal(financeState == "issued" ? 200 : 0, confirmed.Result.Total);
        Assert.Equal(new[] { 4, 13 }, await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id)
            .Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
        var junior = Draft("Juniordeltager", Child, false, restOfFestival ? "all" : "none", restOfFestival, restOfFestival, false, false);
        var (beforeStatus, _) = Result(await before.Submit(new SignupSubmitRequestDto
        { Signup = junior, Language = "da", Info = confirmed.Info }, Ct));
        Assert.NotEqual(200, beforeStatus);
        if (financeState == "paid")
            await db.Participants.Where(p => p.Id == id).ExecuteUpdateAsync(setters => setters.SetProperty(p => p.AmountPaid, 1), Ct);
        if (financeState == "provider_pending")
        {
            db.Payments.Add(new Payment { ParticipantId = id, Amount = 1, TransactionId = "synthetic-pending-junior-conversion", PaymentProvider = "foreninglet" });
            await db.SaveChangesAsync(Ct);
        }
        if (financeState == "bank")
            db.ParticipantBankPayments.Add(new ParticipantBankPayment { ParticipantId = id, FestivalYear = 2027, BookingDate = new DateOnly(2027, 2, 4), BankReference = "synthetic junior bank", NormalizedReference = "synthetic junior bank", Amount = 1, RecordedBy = 1, RecordedAt = new Clock().GetUtcNow().UtcDateTime });
        if (financeState == "checkout_job")
        {
            var submission = new SignupSubmission
            {
                Token = new string('p', SignupSubmission.TokenLength),
                ParticipantId = id,
                Language = "da",
                CreatedAt = new Clock().GetUtcNow().UtcDateTime,
                ConfirmedAt = new Clock().GetUtcNow().UtcDateTime
            };
            db.SignupSubmissions.Add(submission);
            await db.SaveChangesAsync(Ct);
            await using var paymentOwner = new Fastasys.Modules.Payments.Persistence.PaymentsDbContext(database.PaymentsOptions);
            paymentOwner.CheckoutJobs.Add(new Fastasys.Modules.Payments.Persistence.ParticipantCheckoutJobRow
            {
                ParticipantId = id,
                SubmissionId = submission.Id,
                State = Fastasys.ApiService.Modules.Payments.Contracts.ParticipantCheckoutState.ReviewRequired,
                CreatedAt = new Clock().GetUtcNow().UtcDateTime,
                UpdatedAt = new Clock().GetUtcNow().UtcDateTime,
                Amount = 1,
                Reason = "synthetic checkout review"
            });
            await paymentOwner.SaveChangesAsync(Ct);
        }
        if (financeState == "ordinary_wish")
            db.ScheduleSignups.Add(new ScheduleSignup { ParticipantId = id, ScheduleId = 10, Role = RunSeatRole.Player, Priority = 1 });
        if (financeState == "assigned")
        {
            var run = new Run { ScheduleId = 10, Room = new Room { Name = "Synthetic ordinary room" }, Number = 1 };
            run.Seats.Add(new RunSeat { ParticipantId = id, Role = RunSeatRole.Player, SeatNumber = 1 });
            db.Runs.Add(run);
        }
        if (financeState == "food")
            db.ParticipantFoods.Add(new ParticipantFood { ParticipantId = id, FoodTypeId = 1, Date = Wednesday.AddDays(3).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), Quantity = 1 });
        if (financeState == "issued")
        {
            var issued = await db.ParticipantWearOrders.SingleAsync(order => order.ParticipantId == id, Ct);
            issued.IsReceived = true;
        }
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var after = SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(), guard);
        var (loadStatus, loaded) = Result(await after.Load(new SignupLoadRequestDto { Id = id, Password = confirmed.Info.Password }, Ct));
        Assert.Equal(200, loadStatus);
        Assert.Equal("Deltager", (string?)loaded.Signup["participant"]);
        var (editStatus, review) = Result(await after.Submit(new SignupSubmitRequestDto
        { Signup = junior, Language = "da", Info = confirmed.Info }, Ct));
        if (financeState != "none" && financeState != "finance_lock")
        {
            Assert.NotEqual(200, editStatus);
            Assert.Contains("junior_transition_staff", review.Result.Errors.ToJsonString());
            Assert.Equal(new[] { 4, 13 }, await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id)
                .Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
            return;
        }
        Assert.True(editStatus == 200, review.Result.Errors.ToJsonString());
        Assert.Equal(250, review.Result.Total);
        if (!restOfFestival) Assert.Contains("junior_removed_ticket", review.Result.Categories.ToJsonString());
        if (financeState == "finance_lock")
        {
            await using var paymentOwner = new Fastasys.Modules.Payments.Persistence.PaymentsDbContext(
                database.PaymentsOptions);
            await using var fence = await Fastasys.Modules.Payments.Hosted.ParticipantCheckoutFence.TrySessionAsync(paymentOwner, id, Ct);
            Assert.NotNull(fence);
            var (heldStatus, heldReceipt) = Result(await after.Confirm(new SignupConfirmRequestDto { Token = review.Token, Info = confirmed.Info }, Ct));
            Assert.NotEqual(200, heldStatus);
            Assert.Contains("junior_transition_staff", heldReceipt.Result.Errors.ToJsonString());
            Assert.Equal(new[] { 4, 13 }, await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id)
                .Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
            return;
        }
        var (editConfirmStatus, receipt) = Result(await after.Confirm(new SignupConfirmRequestDto
        { Token = review.Token, Info = confirmed.Info }, Ct));
        Assert.True(editConfirmStatus == 200, receipt.Result.Errors.ToJsonString());
        Assert.Equal(id, receipt.Info!.Id);
        Assert.Equal(1, await db.Participants.CountAsync(Ct));
        Assert.Equal(restOfFestival ? new[] { 4, 13, 17 } : new[] { 17 },
            await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id).Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
        var (reloadStatus, reloaded) = Result(await after.Load(new SignupLoadRequestDto { Id = id, Password = confirmed.Info.Password }, Ct));
        Assert.Equal(200, reloadStatus);
        Assert.Equal("Juniordeltager", (string?)reloaded.Signup["participant"]);
        Assert.Equal(restOfFestival, (string?)reloaded.Signup["junior:plus"] == "on");
        Assert.Empty(await db.Payments.ToListAsync(Ct));
    }

    [PostgresTheory]
    [InlineData("da", false)]
    [InlineData("en", true)]
    public async Task JuniorDayGroupsRoundTripWithoutPhysicalAssignments(string lang, bool plus)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await Setup(db, 0);
        var day = Wednesday.AddDays(3);
        var existingGame = await db.Activities.SingleAsync(activity => activity.Id == 2, Ct);
        existingGame.Price = 10;
        existingGame.Title = "Junior spil et";
        existingGame.TitleEnglish = "Junior game one";
        db.JuniorSignupGroups.Add(new JuniorSignupGroup
        {
            Id = 101,
            ActivityId = 2,
            ConventionDay = day,
            MaxPlayerWishes = 1,
            Members = [.. Enumerable.Range(11, 4).Select(id => new JuniorSignupGroupMember { ScheduleId = id })],
        });
        for (var index = 2; index <= 4; index++)
        {
            var game = new Activity
            {
                Id = 20 + index,
                Type = ActivityType.Junior,
                Title = $"Junior spil {index}",
                TitleEnglish = $"Junior game {index}",
                MaxPlayersPerTeam = 5,
                Price = index == 2 ? 20 : 0
            };
            db.Activities.Add(game);
            var first = 100 + index * 2;
            var morning = day.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
            var afternoon = day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
            db.Schedules.AddRange(new Schedule { Id = first, ActivityId = game.Id, StartTime = morning, EndTime = morning.AddHours(1) },
                new Schedule { Id = first + 1, ActivityId = game.Id, StartTime = afternoon, EndTime = afternoon.AddHours(1) });
            db.JuniorSignupGroups.Add(new JuniorSignupGroup
            {
                Id = 100 + index,
                ActivityId = game.Id,
                ConventionDay = day,
                MaxPlayerWishes = 0,
                Members = [new() { ScheduleId = first }, new() { ScheduleId = first + 1 }]
            });
        }
        var canceled = await db.Schedules.SingleAsync(run => run.Id == 14, Ct);
        canceled.CancelledAt = new DateTimeOffset(2027, 2, 15, 11, 0, 0, TimeSpan.Zero);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
        var (catalogStatus, catalog) = Result(await controller.GetActivities(Ct));
        Assert.Equal(200, catalogStatus);
        Assert.Equal(4, catalog.JuniorGroups.Count);
        Assert.All(catalog.JuniorGroups, group => Assert.Equal(day, group.Day));
        Assert.Equal(3, catalog.JuniorGroups.Single(group => group.Id == 101).CandidateWindows.Count);
        Assert.DoesNotContain(catalog.Runs, run => run.ActivityId == 2 || run.ActivityId > 20);
        Assert.Contains(catalog.Runs, run => run.Id == 10);

        var signup = Draft("Juniordeltager", Child, false, plus ? "all" : "none", false, false, false, false);
        var choices = new JsonObject
        {
            ["activity-group:101"] = "1",
            ["activity-group:102"] = "1",
            ["activity-group:103"] = "3",
            ["activity-group:104"] = "4"
        };
        if (plus) choices["activity:10"] = "1";
        signup["activity"] = choices;
        choices["activity:11"] = "2";
        var (_, forged) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = lang }, Ct));
        Assert.Null(forged.Token);
        Assert.Contains(forged.Result.Errors["activity"]!.AsArray(), error => (string?)error!["type"] == "grouped_run");
        choices.Remove("activity:11");
        var (quoteStatus, quote) = Result(await controller.Quote(new SignupQuoteRequestDto(signup, lang, null), Ct));
        Assert.Equal(200, quoteStatus);
        Assert.Equal(280, quote.Total);
        var (reviewStatus, review) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = lang }, Ct));
        Assert.True(reviewStatus == 200, review.Result.Errors.ToJsonString());
        Assert.Equal(280, review.Result.Total);
        Assert.Equal(4, review.Result.Categories["activity"]!.AsArray().Count(line => ((string?)line!["key"])!.StartsWith("activity-group:", StringComparison.Ordinal)));
        var (confirmStatus, confirmed) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token }, Ct));
        Assert.True(confirmStatus == 200, confirmed.Result.Errors.ToJsonString());
        Assert.Equal(280, confirmed.Result.Total);
        Assert.NotNull(confirmed.Info);
        var id = confirmed.Info.Id!.Value;
        Assert.Equal(4, await db.JuniorSignupGroupWishes.CountAsync(wish => wish.ParticipantId == id, Ct));
        Assert.Equal(plus ? 1 : 0, await db.ScheduleSignups.CountAsync(wish => wish.ParticipantId == id, Ct));
        Assert.Empty(await db.RunSeats.Where(seat => seat.ParticipantId == id).ToListAsync(Ct));
        Assert.Empty(await db.Payments.ToListAsync(Ct));
        var (loadStatus, loaded) = Result(await controller.Load(new SignupLoadRequestDto { Id = id, Password = confirmed.Info.Password }, Ct));
        Assert.Equal(200, loadStatus);
        Assert.Equal("1", (string?)loaded.Signup["activity-group:101"]);
        Assert.Equal("1", (string?)loaded.Signup["activity-group:102"]);
        Assert.DoesNotContain(loaded.Signup, entry => entry.Key == "activity:11");
        var saved = await db.Participants.AsNoTracking().SingleAsync(p => p.Id == id, Ct);
        var summary = await new Fastasys.ApiService.ReadProjections.Signup.SignupRegistrationSummary(db).ReadAsync(saved, lang, Ct);
        Assert.Contains(lang == "da" ? "Junior spil et" : "Junior game one", summary);
        Assert.Contains(lang == "da" ? "tid tildeles af Junior" : "time assigned by Junior", summary);
        Assert.Equal(1, summary.Split(lang == "da" ? "Junior spil et" : "Junior game one", StringSplitOptions.None).Length - 1);

        // A second registration cannot consume the full group, even though its actual physical members still have capacity.
        var (fullStatus, fullReview) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = lang }, Ct));
        Assert.NotEqual(200, fullStatus);
        Assert.Null(fullReview.Token);
        Assert.Contains(fullReview.Result.Errors["activity"]!.AsArray(), error => (string?)error!["type"] == "full_run");

        // Existing participant's own choice does not consume their own quota, and an edit retains the stable ID.
        choices["activity-group:101"] = "2";
        var (editStatus, editReview) = Result(await controller.Submit(new SignupSubmitRequestDto
        {
            Signup = signup,
            Language = lang,
            Info = confirmed.Info
        }, Ct));
        Assert.True(editStatus == 200, editReview.Result.Errors.ToJsonString());
        var (editConfirmStatus, _) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = editReview.Token, Info = confirmed.Info }, Ct));
        Assert.Equal(200, editConfirmStatus);
        Assert.Equal(2, (await db.JuniorSignupGroupWishes.AsNoTracking().SingleAsync(w => w.ParticipantId == id && w.GroupId == 101, Ct)).Priority);
        Assert.Equal(4, await db.JuniorSignupGroupWishes.CountAsync(w => w.ParticipantId == id, Ct));

        // Synthetic staff allocation fixture: expose only the participant's own assigned group ID.
        var room = new Room { Name = "Synthetic Junior room", Capacity = 10 };
        var allocated = new Run { ScheduleId = 11, Room = room, Number = 1 };
        allocated.Seats.Add(new RunSeat { ParticipantId = id, Role = RunSeatRole.Player, SeatNumber = 1 });
        db.Runs.Add(allocated);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var (_, assigned) = Result(await controller.Load(new SignupLoadRequestDto { Id = id, Password = confirmed.Info.Password }, Ct));
        Assert.Equal(new[] { 101 }, assigned.AssignedJuniorGroupIds);
        choices.Remove("activity-group:101");
        var (_, removeReview) = Result(await controller.Submit(new SignupSubmitRequestDto
        {
            Signup = signup,
            Language = lang,
            Info = confirmed.Info
        }, Ct));
        Assert.Null(removeReview.Token);
        Assert.Contains(removeReview.Result.Errors["activity"]!.AsArray(), error => (string?)error!["type"] == "junior_group_assigned");
        choices["activity-group:101"] = "3";
        var (assignedEditStatus, assignedEditReview) = Result(await controller.Submit(new SignupSubmitRequestDto
        {
            Signup = signup,
            Language = lang,
            Info = confirmed.Info
        }, Ct));
        Assert.True(assignedEditStatus == 200, assignedEditReview.Result.Errors.ToJsonString());
        var (assignedConfirmStatus, _) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = assignedEditReview.Token, Info = confirmed.Info }, Ct));
        Assert.Equal(200, assignedConfirmStatus);
        Assert.Equal(3, (await db.JuniorSignupGroupWishes.AsNoTracking().SingleAsync(w => w.ParticipantId == id && w.GroupId == 101, Ct)).Priority);
        Assert.Equal(allocated.Id, (await db.RunSeats.AsNoTracking().SingleAsync(seat => seat.ParticipantId == id, Ct)).RunId);

        var (retryStatus, _) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token }, Ct));
        Assert.NotEqual(200, retryStatus);
        Assert.Equal(1, await db.Participants.CountAsync(Ct));
    }

    [PostgresFact]
    public async Task StaffAssignedFreeloaderCannotBecomeANewSelfServeCategoryAndKeepsStaffTicketWhenEditing()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await Setup(db, 0);
        var participant = new Participant
        {
            FirstName = "Existing synthetic Freeloader",
            Email = "synthetic@example.invalid",
            CategoryId = 5,
            BirthDate = new DateOnly(1986, 4, 24),
            Pronouns = "ask",
            PasswordHash = TestHelper.GetSeedPasswordHash("123456"),
        };
        var staffTicket = Ticket(19, 50, TicketKind.Other);
        staffTicket.IsOfferedInSignup = false;
        db.ParticipantTickets.Add(new ParticipantTicket { Participant = participant, TicketType = staffTicket });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
        var signup = Draft("Freeloader", Adult, false, "all", false, false, false, false);
        var (newStatus, _) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = "en" }, Ct));
        Assert.NotEqual(200, newStatus);
        var info = new SignupInfoDto { Id = participant.Id, Password = "123456" };
        var (_, loaded) = Result(await controller.Load(new SignupLoadRequestDto { Id = participant.Id, Password = info.Password }, Ct));
        Assert.Equal("Freeloader", (string?)loaded.Signup["participant"]);
        var (reviewStatus, review) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = "en", Info = info }, Ct));
        Assert.True(reviewStatus == 200, review.Result.Errors.ToJsonString());
        Assert.Equal(525, review.Result.Total);
        var (confirmedStatus, confirmed) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token, Info = info }, Ct));
        Assert.Equal(200, confirmedStatus);
        Assert.Equal(525, confirmed.Result.Total);
        Assert.Equal(5, (await db.Participants.AsNoTracking().SingleAsync(Ct)).CategoryId);
        Assert.Equal(new[] { 1, 19 }, await db.ParticipantTickets.AsNoTracking().Select(t => t.TicketTypeId).OrderBy(n => n).ToArrayAsync(Ct));
    }

    [PostgresTheory]
    [InlineData("none")]
    [InlineData("quantity")]
    [InlineData("price")]
    [InlineData("new_order")]
    [InlineData("participant_lock")]
    [InlineData("participant_deleted")]
    public async Task HiddenFoodIsNotSelectableAndStaffAssignedPortionsSurviveSelfService(string concurrentChange)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        await Setup(db, 0);
        var serving = await db.FoodServings.Include(s => s.FoodTypes).SingleAsync(Ct);
        var hidden = new FoodType
        {
            Id = 2,
            Name = "Skjult menu",
            NameEnglish = "Hidden menu",
            Price = 85,
            MealPeriod = MealPeriod.Dinner,
            IsOfferedInSignup = false,
            DescriptionDanish = "Særlig ret",
            DescriptionEnglish = "Special dish"
        };
        db.FoodTypes.Add(hidden);
        serving.FoodTypes.Add(hidden);
        await db.SaveChangesAsync(Ct);
        var hiddenId = hidden.Id;
        db.ChangeTracker.Clear();
        var controller = SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(),
            new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
        var signup = Draft("Deltager", Adult, false, "all", false, false, false, false);
        signup["food"] = new JsonObject { ["food:1"] = hiddenId.ToString() };
        var (_, forged) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = "da" }, Ct));
        Assert.Null(forged.Token);
        Assert.NotEmpty(forged.Result.Errors);
        signup["food"] = new JsonObject();
        var (status, review) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = "da" }, Ct));
        Assert.Equal(200, status);
        Assert.Equal(475, review.Result.Total);
        var (_, confirmed) = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Token }, Ct));
        var info = Assert.IsType<SignupInfoDto>(confirmed.Info);
        var id = info.Id!.Value;
        db.ParticipantFoods.Add(new ParticipantFood { ParticipantId = id, FoodTypeId = hiddenId, Date = serving.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), Quantity = 2 });
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        var (_, loaded) = Result(await controller.Load(new SignupLoadRequestDto { Id = id, Password = info.Password }, Ct));
        var retained = Assert.Single(loaded.RetainedFood!);
        Assert.Equal(hiddenId, retained.FoodTypeId);
        Assert.Equal(2, retained.Quantity);
        Assert.Equal(85, retained.UnitPrice);
        Assert.False(loaded.Signup.ContainsKey("food:1"));
        foreach (var typeId in new[] { hiddenId, 1 })
        {
            signup["food"] = new JsonObject { ["food:1"] = typeId.ToString() };
            var (_, rejected) = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = signup, Language = "en", Info = info }, Ct));
            Assert.Null(rejected.Token);
            Assert.NotEmpty(rejected.Result.Errors);
        }
        signup["food"] = new JsonObject();
        var (editStatus, editReview) = Result(await controller.Submit(new SignupSubmitRequestDto
        { Signup = signup, Language = "en", Info = info }, Ct));
        Assert.True(editStatus == 200, editReview.Result.Errors.ToJsonString());
        Assert.Equal(645, editReview.Result.Total);
        if (concurrentChange == "participant_deleted")
        {
            // Authentication has succeeded, but the submission transaction has not yet started.
            // Delete the annulled participant here; normal cascade removes the stale token and orders.
            var gate = new PauseBeforeConfirmTransaction();
            await using var confirming = new FastasysDbContext(new DbContextOptionsBuilder<FastasysDbContext>(database.Options)
                .AddInterceptors(gate).Options);
            var controllerAfterAuth = SignupModuleTestServices.Create(confirming, Options.Create(Convention), new Clock(),
                new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
            var pending = controllerAfterAuth.Confirm(new SignupConfirmRequestDto { Token = editReview.Token, Info = info }, Ct);
            await gate.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            try
            {
                await using var staff = new FastasysDbContext(database.Options);
                await staff.Database.ExecuteSqlInterpolatedAsync($"""UPDATE participants SET "IsAnnulled" = true WHERE "Id" = {id}""", Ct);
                await staff.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM participants WHERE "Id" = {id}""", Ct);
                Assert.False(await staff.Participants.AsNoTracking().AnyAsync(row => row.Id == id, Ct));
                Assert.False(await staff.ParticipantFoods.AsNoTracking().AnyAsync(row => row.ParticipantId == id, Ct));
            }
            finally
            {
                gate.Resume.TrySetResult();
            }
            var (missingStatus, missing) = Result(await pending.WaitAsync(TimeSpan.FromSeconds(10), Ct));
            Assert.Equal(404, missingStatus);
            Assert.Equal("unknown_token", (string?)missing.Result.Errors["confirm"]?[0]?["type"]);
            Assert.Null(missing.Info);
            return;
        }
        if (concurrentChange != "none")
        {
            await using var staff = new FastasysDbContext(database.Options);
            await using var transaction = await staff.Database.BeginTransactionAsync(Ct);
            var expectedLock = concurrentChange == "quantity" ? "FoodServings" : "FoodTypes";
            // Match staff SetOrder's serving lock, or catalog/OrderFood's type lock.
            if (concurrentChange == "participant_lock")
                await staff.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM participants WHERE "Id" = {id} FOR UPDATE""", Ct);
            else if (concurrentChange == "quantity")
                await staff.Database.ExecuteSqlRawAsync("""SELECT 1 FROM "FoodServings" WHERE "Id" = 1 FOR UPDATE""", Ct);
            else
                await staff.Database.ExecuteSqlInterpolatedAsync($"""SELECT 1 FROM "FoodTypes" WHERE "Id" = {hiddenId} FOR NO KEY UPDATE""", Ct);
            await using var confirming = new FastasysDbContext(database.Options);
            var concurrentController = SignupModuleTestServices.Create(confirming, Options.Create(Convention), new Clock(),
                new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
            var pending = concurrentController.Confirm(new SignupConfirmRequestDto { Token = editReview.Token, Info = info }, Ct);
            if (concurrentChange == "participant_lock")
            {
                var (lockedStatus, lockedResponse) = Result(await pending.WaitAsync(TimeSpan.FromSeconds(10), Ct));
                Assert.Equal(409, lockedStatus);
                Assert.Equal("review_required", (string?)lockedResponse.Result.Errors["confirm"]?[0]?["type"]);
                Assert.Null(lockedResponse.Info);
                // The participant row is still owned by staff, so cascading the food rows cannot wait on confirmation.
                await staff.Database.ExecuteSqlInterpolatedAsync($"""UPDATE participants SET "IsAnnulled" = true WHERE "Id" = {id}""", Ct);
                await staff.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM participants WHERE "Id" = {id}""", Ct);
                await transaction.CommitAsync(Ct);
                Assert.False(await staff.Participants.AsNoTracking().AnyAsync(row => row.Id == id, Ct));
                Assert.False(await staff.ParticipantFoods.AsNoTracking().AnyAsync(row => row.ParticipantId == id, Ct));
                return;
            }
            await using var observer = new FastasysDbContext(database.Options);
            var waiting = false;
            for (var attempt = 0; attempt < 150 && !pending.IsCompleted; attempt++)
            {
                var query = "%" + expectedLock + "%FOR%UPDATE%";
                waiting = await observer.Database.SqlQuery<int>($"""
                    SELECT count(*)::int AS "Value" FROM pg_stat_activity
                    WHERE datname=current_database() AND wait_event_type='Lock' AND query LIKE {query}
                    """).SingleAsync(Ct) > 0;
                if (waiting) break;
                await Task.Delay(50, Ct);
            }
            Assert.True(waiting, "Confirmation must wait for the same food lock used by staff.");
            Assert.False(pending.IsCompleted);
            if (concurrentChange == "quantity")
                await staff.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "ParticipantFoods" SET "Quantity" = 3 WHERE "ParticipantId" = {id} AND "FoodTypeId" = {hiddenId}""", Ct);
            else if (concurrentChange == "price")
                await staff.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "FoodTypes" SET "Price" = 90 WHERE "Id" = {hiddenId}""", Ct);
            else
            {
                // A legacy staff order holds the type lock first; its participant FK must not deadlock.
                var nextDate = serving.Date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                await staff.Database.ExecuteSqlInterpolatedAsync($"""INSERT INTO "ParticipantFoods" ("ParticipantId", "FoodTypeId", "Date", "Quantity") VALUES ({id}, {hiddenId}, {nextDate}, 1)""", Ct);
            }
            await transaction.CommitAsync(Ct);
            var (conflictStatus, conflict) = Result(await pending.WaitAsync(TimeSpan.FromSeconds(15), Ct));
            Assert.Null(conflict.Info);
            Assert.Equal(409, conflictStatus);
            Assert.Equal(concurrentChange == "new_order" ? "review_required" : "price_changed",
                (string?)conflict.Result.Errors["confirm"]?[0]?["type"]);
            if (concurrentChange != "new_order")
                Assert.Equal(concurrentChange == "quantity" ? 730 : 655, conflict.Result.Total);
            Assert.Null(await observer.SignupSubmissions.AsNoTracking().Where(row => row.Token == editReview.Token).Select(row => row.ConfirmedAt).SingleAsync(Ct));
            Assert.Equal(475, await observer.Participants.AsNoTracking().Where(row => row.Id == id).Select(row => row.OriginalPrice).SingleAsync(Ct));
            Assert.Empty(await observer.Payments.AsNoTracking().ToListAsync(Ct));
            return;
        }
        var (confirmStatus, edited) = Result(await controller.Confirm(new SignupConfirmRequestDto
        { Token = editReview.Token, Info = info }, Ct));
        Assert.Equal(200, confirmStatus);
        Assert.Equal(645, edited.Result.Total);
        var saved = await db.ParticipantFoods.AsNoTracking().SingleAsync(f => f.ParticipantId == id, Ct);
        Assert.Equal(hiddenId, saved.FoodTypeId);
        Assert.Equal(2, saved.Quantity);
    }

    private sealed class PauseBeforeConfirmTransaction : Microsoft.EntityFrameworkCore.Diagnostics.DbTransactionInterceptor
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbTransaction>> TransactionStartingAsync(
            System.Data.Common.DbConnection connection, Microsoft.EntityFrameworkCore.Diagnostics.TransactionStartingEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbTransaction> result, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Resume.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            return result;
        }
    }

    private static int OrganizerAreaFor(string birthDate, bool extras) => extras ? 1 : birthDate == Youth ? 2 : 3;

    private static (int, T) Result<T>(ActionResult<T> result)
    {
        var response = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        return (response.StatusCode ?? 200, Assert.IsAssignableFrom<T>(response.Value));
    }

    private static SignupPageDefinition SeedPage(string key)
    {
        var seed = SignupFormSeed.ReadResources("pages").Single(p => p.Key == key);
        return SignupFormJson.ParsePage(SignupFormSeed.PageFromSeed(seed.Key, seed.Json));
    }

    private static SignupItemDefinition Item(string key, string type = "checkbox", bool required = false) =>
        new() { FieldKey = key, Type = type, Required = required };

    private static SignupFormPage Page(string key, int order, string? module, params SignupItemDefinition[] items) => new()
    {
        Key = key,
        Definition = SignupFormJson.Serialize(new SignupPageDefinition
        {
            Order = order,
            Sections = [new SignupSectionDefinition { Items = items },
                .. module is null ? [] : new[] { new SignupSectionDefinition { Module = module } }],
            Advanced = SeedPage(key).Advanced,
        }),
    };

    private static TicketType Ticket(int id, int price, TicketKind kind, TicketAgeGroup age = TicketAgeGroup.All,
        bool alea = false, bool organizer = false, bool family = false, int? day = null) => new()
        {
            Id = id,
            Name = $"Synthetic ticket {id}",
            Price = price,
            Kind = kind,
            AgeGroup = age,
            Day = Wednesday.AddDays(day ?? 0),
            IsAllConvention = day is null,
            IsForAleaMembers = alea,
            IsForOrganizers = organizer,
            IsFastaFamily = family,
            IsOfferedInSignup = true,
        };

    internal static async Task Setup(FastasysDbContext db, int existingJuniors)
    {
        var settings = await db.SignupSettings.SingleAsync(Ct);
        settings.IsOpen = true;
        settings.DatesRevision = 1;
        settings.SignupStart = Convention.SignupStart;
        settings.SignupEnd = Convention.SignupEnd;
        settings.ConventionStart = Convention.Start;
        settings.ConventionEnd = Convention.End;
        settings.JuniorSignupStart = new DateTime(2027, 2, 6, 12, 0, 0);
        foreach (var seed in SignupFormSeed.ReadResources("config").Where(c => c.Key is "main" or "activities"))
            db.SignupConfigModules.Add(new SignupConfigModule { Key = seed.Key, Definition = SignupFormSeed.ConfigFromSeed(seed.Json) });
        var practical = SeedPage("practical").Sections!.SelectMany(s => s.Items ?? []).Where(i => i.FieldKey is not null).ToDictionary(i => i.FieldKey!);
        db.SignupFormPages.AddRange(
            Page("practical", 1, "pronouns", practical["participant"], practical["misc:alea"], Item("fornavn", "text_input", true),
                Item("birthdate", "date", true), Item("email", "email", true), Item("gdpr_accept", "checkbox", true)),
            Page("junior", 2, null, Item("junior:entrance", "checkbox", true), Item("junior:plus"), Item("junior:contact_name", "text_input", true),
                Item("junior:contact_number", "telephone", true), Item("junior:contact_mail", "email", true)),
            Page("organizer", 3, null, Item("work_area", "text_input", true)),
            Page("entry", 4, null, Item("entry:partout"), Item("entry:4"), Item("sleeping:partout"), Item("sleeping:4"),
                Item("sleeping_area:regular"), Item("sleeping_area:family"), Item("misc:mattres")),
            Page("activity", 5, "activities", Item("activity_language:dansk"), Item("activity_language:engelsk")),
            Page("food", 6, "food"), Page("wear", 7, "wear"));
        db.TicketTypes.AddRange(
            Ticket(1, 475, TicketKind.Entrance), Ticket(2, 350, TicketKind.Entrance, alea: true),
            Ticket(3, 225, TicketKind.Entrance, alea: true, organizer: true),
            Ticket(4, 0, TicketKind.Entrance, TicketAgeGroup.Child), Ticket(5, 350, TicketKind.Entrance, TicketAgeGroup.Young),
            Ticket(6, 225, TicketKind.Entrance, TicketAgeGroup.Young, alea: true),
            Ticket(7, 100, TicketKind.Entrance, TicketAgeGroup.Young, alea: true, organizer: true), Ticket(8, 100, TicketKind.AleaMembership),
            Ticket(9, 175, TicketKind.Entrance, day: 3), Ticket(10, 250, TicketKind.Sleeping),
            Ticket(11, 50, TicketKind.Sleeping, organizer: true), Ticket(12, 500, TicketKind.Sleeping, family: true),
            Ticket(13, 0, TicketKind.Sleeping, TicketAgeGroup.Child, family: true), Ticket(14, 200, TicketKind.Mattress),
            Ticket(15, 100, TicketKind.Sleeping, day: 3), Ticket(16, 25, TicketKind.Parent),
            Ticket(17, 250, TicketKind.Junior), Ticket(18, 0, TicketKind.JuniorReserve));
        var regular = new Activity { Id = 1, Title = "Synthetic regular activity", Type = ActivityType.Scenario, MaxPlayersPerTeam = 5, GameMastersPerTeam = 1 };
        var junior = new Activity { Id = 2, Title = "Synthetic Junior activity", Type = ActivityType.Junior, MaxPlayersPerTeam = 5 };
        db.Activities.AddRange(regular, junior);
        for (var i = 0; i < 5; i++)
        {
            var start = new DateTime(2027, 3, 27, 8 + i, 0, 0, DateTimeKind.Utc);
            db.Schedules.Add(new Schedule { Id = i + 10, ActivityId = i == 0 ? regular.Id : junior.Id, StartTime = start, EndTime = start.AddHours(1) });
        }
        db.Activities.AddRange(new Activity { Id = 3, Title = "Synthetic BoardGame", Type = ActivityType.BoardGame, MaxPlayersPerTeam = 5 },
            new Activity { Id = 4, Title = "Synthetic FastaQuest", Type = ActivityType.Quest, MaxPlayersPerTeam = 5 });
        db.Schedules.AddRange(new Schedule { Id = 15, ActivityId = 3, StartTime = new DateTime(2027, 3, 27, 14, 0, 0, DateTimeKind.Utc), EndTime = new DateTime(2027, 3, 27, 15, 0, 0, DateTimeKind.Utc) },
            new Schedule { Id = 16, ActivityId = 4, StartTime = new DateTime(2027, 3, 27, 15, 0, 0, DateTimeKind.Utc), EndTime = new DateTime(2027, 3, 27, 16, 0, 0, DateTimeKind.Utc) });
        var wear = new WearType { Id = 1, NameDanish = "Synthetic Junior shirt", NameEnglish = "Synthetic Junior shirt", IsRequired = true, MaxOrder = 1 };
        db.WearPrices.Add(new WearPrice { Id = 1, WearType = wear, ParticipantCategoryId = ParticipantCategory.JuniorId, Price = 0 });
        var shirt = new WearType { Id = 2, NameDanish = "Synthetic festival shirt", NameEnglish = "Synthetic festival shirt", MaxOrder = 1 };
        var size = new WearAttribute { Id = 20, Kind = WearAttributeKind.Size, NameDanish = "Synthetic size", NameEnglish = "Synthetic size" };
        db.WearPrices.AddRange(new WearPrice { Id = 2, WearType = shirt, ParticipantCategoryId = ParticipantCategory.ParticipantId, Price = 200 },
            new WearPrice { Id = 3, WearType = shirt, ParticipantCategoryId = ParticipantCategory.OrganizerId, Price = 100 });
        db.Add(new WearVariantAttribute { WearType = shirt, Attribute = size });
        var dish = new FoodType { Id = 1, Name = "Synthetic meal", NameEnglish = "Synthetic meal", Price = 85, MealPeriod = MealPeriod.Dinner };
        db.FoodServings.Add(new FoodServing
        {
            Id = 1,
            Date = Wednesday.AddDays(3),
            MealPeriod = MealPeriod.Dinner,
            StartsAt = new TimeOnly(17, 0),
            EndsAt = new TimeOnly(18, 0),
            FoodTypes = [dish]
        });
        db.Participants.AddRange(Enumerable.Range(1, existingJuniors).Select(i => new Participant
        {
            FirstName = $"Existing synthetic Junior {i}",
            CategoryId = ParticipantCategory.JuniorId,
        }));
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
    }

    internal static JsonObject Draft(string category, string birthDate, bool alea, string entrance, bool sleeping, bool family, bool mattress, bool extras)
    {
        var signup = new JsonObject
        {
            ["practical"] = new JsonObject
            {
                ["participant"] = category,
                ["fornavn"] = "Synthetic",
                ["birthdate"] = birthDate,
                ["email"] = "synthetic@example.invalid",
                ["gdpr_accept"] = "on",
                ["pronouns"] = "ask",
                ["misc:alea"] = alea ? "on" : "off",
            },
        };
        if (category == "Arrangør") signup["organizer"] = new JsonObject { ["work_area"] = OrganizerAreaFor(birthDate, extras).ToString(System.Globalization.CultureInfo.InvariantCulture) };
        if (entrance != "none")
        {
            var entry = new JsonObject { [entrance == "all" ? "entry:partout" : "entry:4"] = "on" };
            if (sleeping)
            {
                entry[entrance == "all" ? "sleeping:partout" : "sleeping:4"] = "on";
                entry[family ? "sleeping_area:family" : "sleeping_area:regular"] = "on";
                if (mattress) entry["misc:mattres"] = "on";
            }
            signup["entry"] = entry;
        }
        if (category == "Juniordeltager")
        {
            signup["junior"] = new JsonObject
            {
                ["junior:entrance"] = "on",
                ["junior:plus"] = entrance == "none" ? "off" : "on",
                ["junior:contact_name"] = "Synthetic guardian",
                ["junior:contact_number"] = "12345678",
                ["junior:contact_mail"] = "guardian@example.invalid",
            };
            signup["activity"] = new JsonObject { ["activity:11"] = "1", ["activity:12"] = "2", ["activity:13"] = "3", ["activity:14"] = "4" };
            if (entrance != "none") signup["activity"]!["activity:10"] = "1";
            signup["wear"] = new JsonObject { ["wear_orders"] = new JsonArray(new JsonObject { ["wear_id"] = 1, ["amount"] = 1 }) };
        }
        else if (category != "Forælder") signup["activity"] = new JsonObject { ["activity:10"] = "1" };
        if (extras)
        {
            signup["activity"]!["activity:15"] = "2";
            signup["activity"]!["activity:16"] = "3";
            signup["food"] = new JsonObject { ["food:1"] = "1" };
            if (signup["wear"] is null) signup["wear"] = new JsonObject { ["wear_orders"] = new JsonArray() };
            signup["wear"]!["wear_orders"]!.AsArray().Add(new JsonObject
            { ["wear_id"] = 2, ["amount"] = 1, ["attributes"] = new JsonArray(20) });
        }
        return signup;
    }
}
