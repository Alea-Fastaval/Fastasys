using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Wear.Distribution;
using Fastasys.Modules.Wear.Persistence;
using Fastasys.ApiService.Modules.Wear.Catalog;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Microsoft.EntityFrameworkCore.Storage;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public sealed class IssuedWearSignupPostgresTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly ConventionOptions Convention = new()
    {
        Start = new DateOnly(2027, 3, 24),
        End = new DateOnly(2027, 3, 29),
        SignupStart = new DateOnly(2027, 2, 1),
        SignupEnd = new DateOnly(2027, 2, 26)
    };
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);
    }
    private static SignupController Signup(FastasysDbContext db) => SignupModuleTestServices.Create(db, Options.Create(Convention), new Clock(),
        new SignupPasswordGuard(Options.Create(new SignupClientOptions())));
    private static (int Status, T Response) Result<T>(ActionResult<T> result)
    {
        var response = Assert.IsAssignableFrom<ObjectResult>(result.Result);
        return (response.StatusCode ?? 200, Assert.IsAssignableFrom<T>(response.Value));
    }
    private static JsonObject Draft(bool organizer = false) => SignupParticipantProfilesPostgresTests.Draft(organizer ? "Arrangør" : "Deltager", "1986-04-24", organizer, "all", false, false, false, false);
    private static JsonObject Order(int? id = null, int amount = 1, int size = 20)
    {
        var row = new JsonObject { ["wear_id"] = 2, ["amount"] = amount, ["attributes"] = new JsonObject { ["size"] = size } };
        if (id.HasValue) row["id"] = id.Value;
        return row;
    }
    private static JsonObject WithWear(JsonObject draft, params JsonObject[] orders)
    {
        draft["wear"] = new JsonObject { ["wear_orders"] = new JsonArray(orders.Select(order => (JsonNode)order.DeepClone()).ToArray()) };
        return draft;
    }
    private static async Task<(SignupInfoDto Info, int Issued, int Unissued)> Register(PostgresTestDatabase database, string lang)
    {
        await using var db = new FastasysDbContext(database.Options);
        await SignupParticipantProfilesPostgresTests.Setup(db, 0);
        var shirt = await db.WearTypes.SingleAsync(wear => wear.Id == 2, Ct);
        shirt.MaxOrder = 5;
        await db.SaveChangesAsync(Ct);
        var controller = Signup(db);
        var reviewed = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = WithWear(Draft(), Order(), Order()), Language = lang }, Ct));
        Assert.True(reviewed.Status == 200, reviewed.Response.Result.Errors.ToJsonString());
        Assert.Equal(875, reviewed.Response.Result.Total);
        var confirmed = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = reviewed.Response.Token }, Ct));
        Assert.Equal(200, confirmed.Status);
        var orders = await db.ParticipantWearOrders.AsNoTracking().Where(row => row.ParticipantId == confirmed.Response.Info!.Id).OrderBy(row => row.Id).ToListAsync(Ct);
        Assert.Equal(2, orders.Count);
        // Identical lower-ID unissued item must not accidentally replace the issued higher-ID item.
        await using var wear = new WearDbContext(database.WearOptions);
        Assert.Equal(confirmed.Response.Info!.Id, await new WearOrderEditor(wear).SetReceivedAsync(orders[1].Id, true));
        return (confirmed.Response.Info!, orders[1].Id, orders[0].Id);
    }

    [PostgresTheory]
    [InlineData("da")]
    [InlineData("en")]
    public async Task IssuedOrdersStayExactAndUnissuedOrdersRemainEditable(string lang)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        var (info, issued, unissued) = await Register(database, lang);
        await using var db = new FastasysDbContext(database.Options);
        var controller = Signup(db);
        var loaded = Result(await controller.Load(new SignupLoadRequestDto { Id = info.Id, Password = info.Password }, Ct));
        Assert.Equal(200, loaded.Status);
        var lines = loaded.Response.Signup["wear_orders"]!.AsArray();
        var readonlyLine = Assert.Single(lines, row => (bool?)row!["is_received"] == true)!;
        Assert.Equal(issued, (int?)readonlyLine["id"]);
        Assert.Equal(200, (int?)readonlyLine["price"]);
        Assert.Equal(20, (int?)readonlyLine["attribute_ids"]![0]);
        Assert.Equal("Synthetic festival shirt", (string?)readonlyLine["name"]![lang]);
        Assert.Equal("Synthetic size", (string?)readonlyLine["attribute_names"]![0]![lang]);
        var wrongPrice = Order(issued); wrongPrice["price"] = 1;
        foreach (var attempted in new[]
        {
            WithWear(Draft(), Order()), WithWear(Draft(), Order(issued, 2)), WithWear(Draft(), Order(issued, 1, 21)),
            WithWear(Draft(), wrongPrice), WithWear(Draft(), Order(issued), Order(issued)), WithWear(Draft(), Order(unissued)), Draft(),
        })
        {
            var refused = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = attempted, Language = lang, Info = info }, Ct));
            Assert.Equal(400, refused.Status);
            Assert.Null(refused.Response.Token);
            Assert.Contains(refused.Response.Result.Errors["wear"]!.AsArray(), error => (string?)error!["type"] == "wear_received");
        }
        // Change participant category and remove the unissued duplicate. Organizer price is 100; issued row must remain at 200.
        var valid = WithWear(Draft(organizer: true), Order(issued), Order());
        valid["practical"]!["fornavn"] = "Synthetic edited";
        var review = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = valid, Language = lang, Info = info }, Ct));
        Assert.True(review.Status == 200, review.Response.Result.Errors.ToJsonString());
        Assert.Equal(625, review.Response.Result.Total);
        var done = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = review.Response.Token, Info = info }, Ct));
        Assert.True(done.Status == 200, done.Response.Result.Errors.ToJsonString());
        Assert.Equal(625, done.Response.Result.Total);
        var saved = await db.ParticipantWearOrders.AsNoTracking().Include(order => order.Attributes).Where(order => order.ParticipantId == info.Id).ToListAsync(Ct);
        Assert.Equal(2, saved.Count);
        var retained = Assert.Single(saved, order => order.IsReceived);
        Assert.Equal((issued, 2, 1), (retained.Id, retained.WearPriceId, retained.Amount));
        Assert.Equal(20, Assert.Single(retained.Attributes).AttributeId);
        var changed = Assert.Single(saved, order => !order.IsReceived);
        Assert.Equal(3, changed.WearPriceId);
        Assert.DoesNotContain(saved, row => row.Id == unissued);
        Assert.Equal(625m, (await db.Participants.AsNoTracking().SingleAsync(p => p.Id == info.Id, Ct)).OriginalPrice);
        db.ChangeTracker.Clear();
        // If the whole Wear page disappears, existing orders and charge must be retained, not zeroed.
        db.SignupFormPages.Remove(await db.SignupFormPages.SingleAsync(page => page.Key == "wear", Ct));
        await db.SaveChangesAsync(Ct);
        var hidden = Result(await controller.Submit(new SignupSubmitRequestDto { Signup = Draft(organizer: true), Language = lang, Info = info }, Ct));
        Assert.True(hidden.Status == 200, hidden.Response.Result.Errors.ToJsonString());
        Assert.Equal(625, hidden.Response.Result.Total);
        var hiddenConfirm = Result(await controller.Confirm(new SignupConfirmRequestDto { Token = hidden.Response.Token, Info = info }, Ct));
        Assert.Equal(200, hiddenConfirm.Status);
        Assert.Equal(625, hiddenConfirm.Response.Result.Total);
        Assert.True((await db.ParticipantWearOrders.AsNoTracking().SingleAsync(row => row.Id == issued, Ct)).IsReceived);
        Assert.Empty(await db.Payments.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task TwoUnrelatedSignupsCanConfirmTheSameWearTypeUnderSharedCatalogueLock()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var setup = new FastasysDbContext(database.Options);
        await SignupParticipantProfilesPostgresTests.Setup(setup, 0);
        var firstDraft = WithWear(Draft(), Order());
        var secondDraft = WithWear(Draft(), Order());
        secondDraft["practical"]!["email"] = "second@example.invalid";
        secondDraft["activity"] = new JsonObject { ["activity:15"] = "1" };
        var firstReview = Result(await Signup(setup).Submit(new SignupSubmitRequestDto { Signup = firstDraft, Language = "da" }, Ct));
        var secondReview = Result(await Signup(setup).Submit(new SignupSubmitRequestDto { Signup = secondDraft, Language = "en" }, Ct));
        Assert.True(firstReview.Status == 200, firstReview.Response.Result.Errors.ToJsonString());
        Assert.True(secondReview.Status == 200, secondReview.Response.Result.Errors.ToJsonString());
        // Hold the exact signup catalogue fence throughout both confirmations. An exclusive type lock
        // would force both unrelated participants to 409 even though no staff change is in progress.
        await using var held = new FastasysDbContext(database.Options);
        await using var tx = await held.Database.BeginTransactionAsync(Ct);
        Assert.True(await ParticipantModuleTestServices.Resolve<IWearSignupWrites>(held)
            .LockForReviewAsync(null, [2], tx.GetDbTransaction(), Ct));
        async Task<(int Status, SignupConfirmResponseDto Response)> Confirm(string? token)
        {
            await using var db = new FastasysDbContext(database.Options);
            return Result(await Signup(db).Confirm(new SignupConfirmRequestDto { Token = token }, Ct));
        }
        var results = await Task.WhenAll(Confirm(firstReview.Response.Token), Confirm(secondReview.Response.Token));
        Assert.All(results, result => Assert.True(result.Status == 200, result.Response.Result.Errors.ToJsonString()));
        Assert.NotEqual(results[0].Response.Info!.Id, results[1].Response.Info!.Id);
        await tx.RollbackAsync(Ct);
        Assert.Equal(2, await setup.ParticipantWearOrders.CountAsync(Ct));
        Assert.Empty(await setup.Payments.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task StaffAddingPreviouslyMissingCategoryPriceWaitsForSignupAndInvalidatesOldReview()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var setup = new FastasysDbContext(database.Options);
        await SignupParticipantProfilesPostgresTests.Setup(setup, 0);
        setup.WearPrices.Remove(await setup.WearPrices.SingleAsync(price => price.Id == 3, Ct));
        await setup.SaveChangesAsync(Ct);
        await setup.Database.ExecuteSqlRawAsync("""SELECT setval(pg_get_serial_sequence('wear_prices', 'Id'), (SELECT MAX("Id") FROM wear_prices))""", Ct);
        var organizer = WithWear(Draft(organizer: true), Order());
        var reviewed = Result(await Signup(setup).Submit(new SignupSubmitRequestDto { Signup = organizer, Language = "da" }, Ct));
        Assert.True(reviewed.Status == 200, reviewed.Response.Result.Errors.ToJsonString());
        Assert.Equal(525, reviewed.Response.Result.Total);
        await using var held = new FastasysDbContext(database.Options);
        await using var tx = await held.Database.BeginTransactionAsync(Ct);
        Assert.True(await ParticipantModuleTestServices.Resolve<IWearSignupWrites>(held)
            .LockForReviewAsync(null, [2], tx.GetDbTransaction(), Ct));
        await using var staff = new WearDbContext(database.WearOptions);
        var updating = new WearTypeOperations(staff).Update(2, new UpdateWearTypeDto
        {
            NameDanish = "Synthetic festival shirt",
            NameEnglish = "Synthetic festival shirt",
            MaxOrder = 1,
            Prices = [new(ParticipantCategory.ParticipantId, 200), new(ParticipantCategory.OrganizerId, 50)],
            Variants = [[20]],
        });
        await using var observer = new FastasysDbContext(database.Options);
        var waiting = false;
        for (var attempt = 0; attempt < 100 && !waiting; attempt++)
        {
            waiting = await observer.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock' AND query LIKE '%FROM wear_types%FOR UPDATE%'").SingleAsync(Ct) > 0;
            if (!waiting) await Task.Delay(50, Ct);
        }
        // Release regardless of the assertion: the isolated staff task must not be stranded waiting.
        await tx.RollbackAsync(Ct);
        var updated = await updating;
        Assert.True(waiting, "Staff must acquire exclusive catalogue fence before adding a missing category price.");
        Assert.Equal(WearCatalogStatus.Ok, updated.Status);
        await using var confirmDb = new FastasysDbContext(database.Options);
        var refused = Result(await Signup(confirmDb).Confirm(new SignupConfirmRequestDto { Token = reviewed.Response.Token }, Ct));
        Assert.Equal(409, refused.Status);
        Assert.Empty(await confirmDb.Participants.ToListAsync(Ct));
        var fresh = Result(await Signup(confirmDb).Submit(new SignupSubmitRequestDto { Signup = organizer, Language = "da" }, Ct));
        Assert.True(fresh.Status == 200, fresh.Response.Result.Errors.ToJsonString());
        Assert.Equal(375, fresh.Response.Result.Total);
        var done = Result(await Signup(confirmDb).Confirm(new SignupConfirmRequestDto { Token = fresh.Response.Token }, Ct));
        Assert.Equal(200, done.Status);
        Assert.Equal(375, done.Response.Result.Total);
        Assert.Empty(await confirmDb.Payments.ToListAsync(Ct));
    }

    [PostgresTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ANewCategoryPriceCannotChangeDuringConfirmation(bool edit)
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        var (info, issued, _) = await Register(database, "en");
        var signup = edit ? WithWear(Draft(organizer: true), Order(issued), Order()) : WithWear(Draft(organizer: true), Order());
        await using var reviewDb = new FastasysDbContext(database.Options);
        var reviewed = Result(await Signup(reviewDb).Submit(new SignupSubmitRequestDto { Signup = signup, Language = "en", Info = edit ? info : null }, Ct));
        Assert.True(reviewed.Status == 200, reviewed.Response.Result.Errors.ToJsonString());
        Assert.Equal(edit ? 625 : 425, reviewed.Response.Result.Total);
        await using var staff = new WearDbContext(database.WearOptions);
        await using var tx = await staff.Database.BeginTransactionAsync(Ct);
        (await staff.WearPrices.SingleAsync(price => price.Id == 3, Ct)).Price = 140;
        await staff.SaveChangesAsync(Ct);
        await using var early = new FastasysDbContext(database.Options);
        var concurrent = Result(await Signup(early).Confirm(new SignupConfirmRequestDto { Token = reviewed.Response.Token, Info = edit ? info : null }, Ct));
        Assert.Equal(409, concurrent.Status);
        await tx.CommitAsync(Ct);
        await using var later = new FastasysDbContext(database.Options);
        var changed = Result(await Signup(later).Confirm(new SignupConfirmRequestDto { Token = reviewed.Response.Token, Info = edit ? info : null }, Ct));
        Assert.Equal(409, changed.Status);
        Assert.Null((await later.SignupSubmissions.AsNoTracking().SingleAsync(row => row.Token == reviewed.Response.Token, Ct)).ConfirmedAt);
        Assert.Equal(1, await later.Participants.CountAsync(Ct));
        var retained = await later.ParticipantWearOrders.AsNoTracking().SingleAsync(row => row.Id == issued, Ct);
        Assert.True(retained.IsReceived);
        Assert.Equal((2, 1), (retained.WearPriceId, retained.Amount));
        Assert.Equal(2, await later.ParticipantWearOrders.CountAsync(Ct));
        Assert.Empty(await later.Payments.ToListAsync(Ct));
    }

    [PostgresFact]
    public async Task StaffHandoutAfterReviewRefusesConcurrentAndLaterConfirmation()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        var (info, issued, unissued) = await Register(database, "en");
        await using var reviewDb = new FastasysDbContext(database.Options);
        var reviewed = Result(await Signup(reviewDb).Submit(new SignupSubmitRequestDto { Signup = WithWear(Draft(), Order(issued)), Language = "en", Info = info }, Ct));
        Assert.True(reviewed.Status == 200, reviewed.Response.Result.Errors.ToJsonString());
        Assert.Equal(675, reviewed.Response.Result.Total);
        await using var staff = new FastasysDbContext(database.Options);
        await using var tx = await staff.Database.BeginTransactionAsync(Ct);
        var toIssue = await staff.ParticipantWearOrders.SingleAsync(row => row.Id == unissued, Ct);
        toIssue.IsReceived = true;
        await staff.SaveChangesAsync(Ct);
        // Staff holds the actual row update lock. Confirmation must refuse rather than wait or delete it.
        await using var confirmDb = new FastasysDbContext(database.Options);
        var concurrent = Result(await Signup(confirmDb).Confirm(new SignupConfirmRequestDto { Token = reviewed.Response.Token, Info = info }, Ct));
        Assert.Equal(409, concurrent.Status);
        await tx.CommitAsync(Ct);
        await using var laterDb = new FastasysDbContext(database.Options);
        var later = Result(await Signup(laterDb).Confirm(new SignupConfirmRequestDto { Token = reviewed.Response.Token, Info = info }, Ct));
        Assert.Equal(400, later.Status);
        Assert.Contains(later.Response.Result.Errors["wear"]!.AsArray(), error => (string?)error!["type"] == "wear_received");
        Assert.Null((await laterDb.SignupSubmissions.AsNoTracking().SingleAsync(row => row.Token == reviewed.Response.Token, Ct)).ConfirmedAt);
        var rows = await laterDb.ParticipantWearOrders.AsNoTracking().Where(row => row.ParticipantId == info.Id).ToListAsync(Ct);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.True(row.IsReceived));
        Assert.Empty(await laterDb.Payments.ToListAsync(Ct));
    }
}
