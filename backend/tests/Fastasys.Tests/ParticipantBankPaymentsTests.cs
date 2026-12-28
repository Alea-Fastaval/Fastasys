using Fastasys.ApiService.Workflows.Participants;
using Fastasys.ApiService.Workflows.Payments;
using Fastasys.ApiService.Modules.Participants.Profile;
using ParticipantsDbContext = Fastasys.Modules.Participants.Persistence.ParticipantsDbContext;
using PaymentsDbContext = Fastasys.Modules.Payments.Persistence.PaymentsDbContext;
using Fastasys.ApiService.Modules.Payments.Bank;
using Fastasys.ApiService.Modules.Payments.Hosted;
using Fastasys.ApiService.Modules.Payments.Contracts;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public class ParticipantBankPaymentsTests
{
    [PostgresFact]
    public async Task RecordsARealBankCreditOnlyOnceAndKeepsCheckInUndoAndReversalSeparate()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var now = new DateTimeOffset(2027, 3, 25, 12, 0, 0, TimeSpan.Zero);
        var clock = new TestClock(now);
        var options = Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) });
        var day = new DateOnly(2026, 12, 1);
        var seed = await db.Privileges.SingleAsync(row => row.Key == ParticipantBankPaymentsController.Manage, ct);
        var financeRole = new Role { Name = "Alea finance", RolePrivileges = [new RolePrivilege { Privilege = seed }] };
        var finance = new User { Username = "alea-finance", Email = "finance@example.test", UserRoles = [new UserRole { Role = financeRole }] };
        var volunteer = new User { Username = "desk-volunteer", Email = "desk@example.test" };
        var person = new Participant { Id = 9871, FirstName = "Test", AmountPaid = 200, CheckInBalance = 100, CheckedInAt = now.UtcDateTime };
        var another = new Participant { Id = 9872, FirstName = "Another" };
        db.AddRange(finance, volunteer, person, another);
        await db.SaveChangesAsync(ct);
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        var ledger = new BankPaymentLedger(owner);
        var payments = new ParticipantBankPaymentsController(db, options, clock, ledger, new ParticipantCoreTestServices(db)) { ControllerContext = Context(finance.Id) };
        var noAccess = new ParticipantBankPaymentsController(db, options, clock, ledger, new ParticipantCoreTestServices(db)) { ControllerContext = Context(volunteer.Id) };
        var input = new RecordBankPayment(day, " BANK-775 ", 250, 1.25m, "Test note");

        Assert.IsType<ForbidResult>(await noAccess.List(person.Id, ct));
        Assert.IsType<ForbidResult>(await noAccess.Record(person.Id, input, ct));
        Assert.IsType<BadRequestObjectResult>(await payments.Record(person.Id, input with { BookingDate = new DateOnly(2027, 3, 26) }, ct));

        var received = Payload(await payments.Record(person.Id, input, ct));
        var entry = received.GetProperty("entry");
        var id = entry.GetProperty("id").GetInt32();
        Assert.Equal(450, received.GetProperty("amountPaid").GetInt32());
        Assert.Equal(2027, entry.GetProperty("festivalYear").GetInt32());
        Assert.Equal("2026-12-01", entry.GetProperty("bookingDate").GetString());
        Assert.Equal(1.25m, entry.GetProperty("bankFee").GetDecimal());
        Assert.Equal(finance.Id, entry.GetProperty("recordedBy").GetInt32());
        Assert.IsType<ConflictObjectResult>(await payments.Record(another.Id, input with { BankReference = "bank-775" }, ct));

        // The legacy participant profile cannot overwrite a recorded bank payment.
        await using var participantOwner = new ParticipantsDbContext(database.ParticipantsOptions);
        var profile = new SaveParticipant(new ProfileStore(participantOwner), ParticipantModuleTestServices.Resolve<IProfileValidationFacts>(db));
        var edit = await profile.UpdateFieldAsync(person.Id, "amountPaid", JsonSerializer.SerializeToElement(5));
        Assert.Equal(ProfileWriteOutcome.Conflict, edit.Outcome);
        await db.Entry(person).ReloadAsync(ct);
        Assert.Equal(450, person.AmountPaid);
        Assert.Equal(ProfileWriteOutcome.Saved,
            (await profile.UpdateFieldAsync(person.Id, "firstName", JsonSerializer.SerializeToElement("Updated"))).Outcome);
        Assert.Equal(450, (await db.Participants.AsNoTracking().SingleAsync(p => p.Id == person.Id, ct)).AmountPaid);
        Assert.IsType<ForbidResult>(await noAccess.Reverse(person.Id, id, new("Attempt"), ct));
        Assert.IsType<NotFoundResult>(await payments.Reverse(another.Id, id, new("Wrong participant"), ct));

        var checkIn = new CheckInController(
            new RecordArrival(db, options, clock, ParticipantModuleTestServices.Resolve<IArrivalFacts>(db), new ParticipantCoreTestServices(db), new CheckInChangeSpy()),
            NullLogger<CheckInController>.Instance)
        { ControllerContext = Context(volunteer.Id) };
        Assert.IsType<OkObjectResult>((await checkIn.Undo(new(person.Id.ToString()), ct)).Result);
        Assert.Equal(350, person.AmountPaid);
        var reversed = Payload(await payments.Reverse(person.Id, id, new("Wrong participant"), ct));
        Assert.Equal(100, reversed.GetProperty("amountPaid").GetInt32());
        Assert.IsType<ConflictObjectResult>(await payments.Reverse(person.Id, id, new("Try twice"), ct));
        var audit = (await db.ParticipantBankPayments.SingleAsync(row => row.Id == id, ct));
        Assert.Equal("Wrong participant", audit.ReversalReason);
        Assert.Equal(finance.Id, audit.ReversedBy);
        Assert.Equal(250, Payload(await payments.Record(another.Id, input, ct)).GetProperty("amountPaid").GetInt32());

        db.RolePrivileges.Remove(financeRole.RolePrivileges.Single());
        await db.SaveChangesAsync(ct);
        Assert.IsType<ForbidResult>(await payments.List(person.Id, ct));
    }


    [PostgresFact]
    public async Task OnlyAuthorizedFinanceCanReleaseAnExternallyClosedKnownInvoiceWithoutChangingTheBalance()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var now = new DateTimeOffset(2027, 3, 25, 12, 0, 0, TimeSpan.Zero);
        var clock = new TestClock(now);
        var options = Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24) });
        var privilege = await db.Privileges.SingleAsync(row => row.Key == ParticipantBankPaymentsController.Manage, ct);
        var role = new Role { Name = "Finance review", RolePrivileges = [new RolePrivilege { Privilege = privilege }] };
        var finance = new User { Username = "finance-review", UserRoles = [new UserRole { Role = role }] };
        var volunteer = new User { Username = "no-finance" };
        var person = new Participant { Id = 9871, FirstName = "Test", AmountPaid = 50 };
        var other = new Participant { Id = 9872, FirstName = "Another" };
        db.AddRange(finance, volunteer, person, other);
        var submission = new SignupSubmission
        {
            Token = new string('b', SignupSubmission.TokenLength),
            ParticipantId = person.Id,
            Language = "da",
            CreatedAt = now.UtcDateTime,
            ConfirmedAt = now.UtcDateTime
        };
        db.SignupSubmissions.Add(submission);
        await db.SaveChangesAsync(ct);
        await using var owner = new PaymentsDbContext(database.PaymentsOptions);
        var row = new Fastasys.Modules.Payments.Persistence.Payment
        {
            ParticipantId = person.Id,
            TransactionId = "FS-fixture",
            PaymentProvider = "ForeningLet",
            Amount = 600,
            ProviderAccountReference = "old-account",
            ProviderMemberId = "123",
            ProviderInvoiceId = "456",
            CheckoutStage = Fastasys.Modules.Payments.Persistence.CheckoutPreparationStage.InvoiceKnown,
            ProtectedCheckoutUrl = "never-return-this",
            SignupSubmissionId = submission.Id,
            ExpectedAmountPaid = 50,
            ReconcileAfter = now.UtcDateTime
        };
        owner.Payments.Add(row);
        owner.CheckoutJobs.Add(new Fastasys.Modules.Payments.Persistence.ParticipantCheckoutJobRow
        {
            ParticipantId = person.Id,
            SubmissionId = submission.Id,
            State = ParticipantCheckoutState.ReviewRequired,
            TransactionId = row.TransactionId,
            CreatedAt = now.UtcDateTime,
            UpdatedAt = now.UtcDateTime,
            Reason = "providerChanged",
            Amount = 600
        });
        var unknown = new Fastasys.Modules.Payments.Persistence.Payment
        {
            ParticipantId = other.Id,
            TransactionId = "FS-unknown",
            PaymentProvider = "ForeningLet",
            Amount = 100,
            ProviderAccountReference = "old-account",
            ProviderInvoiceId = "789",
            CheckoutStage = Fastasys.Modules.Payments.Persistence.CheckoutPreparationStage.InvoiceCreating
        };
        owner.Payments.Add(unknown);
        await owner.SaveChangesAsync(ct);
        owner.ChangeTracker.Clear();
        var hosted = new HostedPaymentReview(owner, clock);
        var ledger = new BankPaymentLedger(owner);
        var payments = new ParticipantBankPaymentsController(db, options, clock, ledger, new ParticipantCoreTestServices(db), hosted) { ControllerContext = Context(finance.Id) };
        var noAccess = new ParticipantBankPaymentsController(db, options, clock, ledger, new ParticipantCoreTestServices(db), hosted) { ControllerContext = Context(volunteer.Id) };
        var input = new ReleaseHostedPayment("456", "External invoice confirmed unpaid and closed", true);

        Assert.IsType<ForbidResult>(await noAccess.ReleaseHosted(person.Id, row.Id, input, ct));
        Assert.IsType<BadRequestObjectResult>(await payments.ReleaseHosted(person.Id, row.Id, input with { ConfirmedExternallyClosed = false }, ct));
        Assert.IsType<ConflictObjectResult>(await payments.ReleaseHosted(other.Id, row.Id, input, ct));
        Assert.IsType<ConflictObjectResult>(await payments.ReleaseHosted(person.Id, row.Id, input with { InvoiceId = "wrong" }, ct));
        Assert.IsType<ConflictObjectResult>(await payments.ReleaseHosted(other.Id, unknown.Id, input with { InvoiceId = "789" }, ct));
        var payload = Payload(await payments.List(person.Id, ct));
        Assert.Contains("456", payload.GetRawText());
        Assert.DoesNotContain("never-return-this", payload.GetRawText());
        Assert.IsType<NoContentResult>(await payments.ReleaseHosted(person.Id, row.Id, input, ct));
        Assert.IsType<ConflictObjectResult>(await payments.ReleaseHosted(person.Id, row.Id, input, ct));
        var result = await owner.Payments.AsNoTracking().SingleAsync(p => p.Id == row.Id, ct);
        Assert.Equal(PaymentStatus.Cancelled, result.Status);
        Assert.Equal(finance.Id, result.ManuallyClosedBy);
        Assert.Equal(input.Reason, result.ManualClosureReason);
        Assert.Null(result.ProtectedCheckoutUrl);
        Assert.Null(result.ReconcileAfter);
        Assert.Equal(50, (await db.Participants.AsNoTracking().SingleAsync(p => p.Id == person.Id, ct)).AmountPaid);
        var checkout = await owner.CheckoutJobs.AsNoTracking().SingleAsync(ct);
        Assert.Equal(ParticipantCheckoutState.Unavailable, checkout.State);
        Assert.Null(checkout.TransactionId);
    }

    private static JsonElement Payload(IActionResult response) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(response).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    private static ControllerContext Context(int userId) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        },
    };

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
