using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Payments.Public;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Workflows.Signup;
using ParticipantsDbContext = Fastasys.Modules.Participants.Persistence.ParticipantsDbContext;
using Fastasys.Modules.Payments.Persistence;
using Fastasys.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fastasys.Tests;

public sealed partial class ForeningLetPaymentTests
{
    private sealed class RecoveryClock : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = new(2027, 2, 15, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Current;
    }

    [PostgresTheory]
    [InlineData("da", "success")]
    [InlineData("en", "ambiguous")]
    [InlineData("en", "success")]
    [InlineData("da", "expiry")]
    [InlineData("en", "changed")]
    [InlineData("da", "stale")]
    [InlineData("en", "staleConcurrent")]
    [InlineData("da", "rereleased")]
    [InlineData("en", "late")]
    [InlineData("en", "annulled")]
    [InlineData("da", "releasedAfterFestival")]
    [InlineData("en", "beforeOpening")]
    [InlineData("da", "unreleased")]
    public async Task RecoveryRequestsAndRedeemsOnlyTheMatchedParticipant(string lang, string mode)
    {
        var clock = new RecoveryClock();
        if (mode == "late") clock.Current = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
        if (mode == "releasedAfterFestival") clock.Current = new(2027, 4, 1, 12, 0, 0, TimeSpan.Zero);
        if (mode == "beforeOpening") clock.Current = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var mail = new ReceiptTransport();
        var provider = new ScriptedHandler();
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new TestWebApplicationFactory();
        await using var baseHost = Host(factory, provider, connectionString: database.ConnectionString, environment: "Production",
            participantCheckout: true, productionApproved: true, receiptMode: "send", receiptTransport: mail);
        await using var host = baseHost.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(clock);
            services.RemoveAll<DbContextOptions<ParticipantsDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ParticipantsDbContext>>();
            services.AddDbContext<ParticipantsDbContext>(options => ModuleDbContexts.ConfigurePostgres(options, database.ConnectionString, ParticipantsDbContext.HistoryTable));
        }));
        using var client = host.CreateClient();
        const string address = "shared@example.invalid";
        const string otherAddress = "wrong@example.invalid";
        const string oldCode = "123456";
        var partnerCode = mode == "ambiguous" ? oldCode : "234567";
        const string reserveCode = "345678";
        int target = 123, partner = 124, reserve = 125, free = 126;
        string originalHash, partnerHash, reserveHash, freeHash;
        await using (var db = new FastasysDbContext(database.Options))
        {
            await SignupParticipantProfilesPostgresTests.Setup(db, 0);
            db.SignupConfigModules.Add(new SignupConfigModule
            {
                Key = SignupPublicRelease.Key,
                Revision = 1,
                Definition = new SignupPublicRelease(1, mode != "unreleased", 1, 2027).Definition()
            });
            originalHash = BCrypt.Net.BCrypt.HashPassword(oldCode);
            partnerHash = BCrypt.Net.BCrypt.HashPassword(partnerCode);
            reserveHash = BCrypt.Net.BCrypt.HashPassword(reserveCode);
            freeHash = BCrypt.Net.BCrypt.HashPassword("456789");
            foreach (var (id, hash, ticket, price, category) in new[]
            {
                (target, originalHash, 1, 475, ParticipantCategory.ParticipantId),
                (partner, partnerHash, 1, 475, ParticipantCategory.ParticipantId),
                (reserve, reserveHash, 18, 0, ParticipantCategory.JuniorId),
                (free, freeHash, 4, 0, ParticipantCategory.ParticipantId)
            })
            {
                var person = new Participant
                {
                    Id = id,
                    FirstName = "Synthetic",
                    LastName = "Fixture",
                    Email = address,
                    PhoneNumber = "+4512345678",
                    BirthDate = new DateOnly(1986, 4, 24),
                    PasswordHash = hash,
                    OriginalPrice = price,
                    CategoryId = category,
                    PreferredLanguage = lang == "en" ? PreferredLanguage.English : PreferredLanguage.Danish
                };
                db.Participants.Add(person);
                db.ParticipantTickets.Add(new ParticipantTicket { ParticipantId = id, TicketTypeId = ticket });
                db.SignupSubmissions.Add(new SignupSubmission
                {
                    Token = id.ToString().PadLeft(SignupSubmission.TokenLength, '0'),
                    ParticipantId = id,
                    Language = lang,
                    Data = JsonSerializer.Serialize(new { practical = new { email = address }, junior = new Dictionary<string, string> { ["junior:contact_mail"] = "guardian@example.invalid" } }),
                    CreatedAt = clock.Current.UtcDateTime.AddDays(-1),
                    ConfirmedAt = clock.Current.UtcDateTime.AddDays(-1)
                });
            }
            await db.SaveChangesAsync(Ct);
        }
        const string requestPath = "/api/signup/code-recovery/request";
        const string redeemPath = "/api/signup/code-recovery/redeem";
        async Task<SignupLoadResponseDto> Load(int id, string code)
        {
            var response = await client.PostAsJsonAsync("/api/signup/load", new { id, password = code }, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<SignupLoadResponseDto>(Ct))!;
        }

        if (mode is "beforeOpening" or "unreleased")
        {
            var response = await client.PostAsJsonAsync(requestPath, new { participantId = target, email = address }, Ct);
            Assert.Equal(mode == "unreleased" ? HttpStatusCode.Forbidden : HttpStatusCode.Accepted, response.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/signup/load", new { id = target, password = oldCode }, Ct)).StatusCode);
            await using var owner = new ParticipantsDbContext(database.ParticipantsOptions);
            Assert.Empty(await owner.CodeRecoveries.ToListAsync(Ct));
            Assert.Equal(0, mail.Calls);
            return;
        }
        if (mode == "ambiguous")
        {
            var ambiguous = await client.PostAsJsonAsync("/api/signup/load", new { id = address, password = oldCode }, Ct);
            Assert.False(ambiguous.IsSuccessStatusCode);
        }
        var original = await Load(target, oldCode);
        var other = await Load(partner, partnerCode);
        Assert.NotNull(original.PaymentLink);
        Assert.NotNull(other.PaymentLink);
        Assert.Null((await Load(reserve, reserveCode)).PaymentLink);
        Assert.Null((await Load(free, "456789")).PaymentLink);
        foreach (var (id, email) in new[] { (target, otherAddress), (99999, address) })
        {
            var response = await client.PostAsJsonAsync(requestPath, new { participantId = id, email }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsStringAsync(Ct));
        }
        await using (var owner = new ParticipantsDbContext(database.ParticipantsOptions))
            Assert.Empty(await owner.CodeRecoveries.ToListAsync(Ct));
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(requestPath, new { participantId = target, email = address }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(requestPath, new { participantId = target, email = address }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync(requestPath, new { participantId = target, email = address }, Ct)).StatusCode);
        Assert.Equal(0, mail.Calls);
        await using (var owner = new ParticipantsDbContext(database.ParticipantsOptions))
        {
            var row = Assert.Single(await owner.CodeRecoveries.ToListAsync(Ct));
            Assert.Equal(target, row.ParticipantId);
            Assert.Equal(clock.Current.UtcDateTime.AddMinutes(15), row.ExpiresAt);
            Assert.NotNull(row.ProtectedSnapshot);
            Assert.Equal(originalHash, (await owner.Participants.SingleAsync(p => p.Id == target, Ct)).PasswordHash);
        }
        async Task<bool> Send()
        {
            await using var scope = host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<SignupCodeRecovery>().SendOneAsync(Ct);
        }
        var sent = await Task.WhenAll(Send(), Send());
        Assert.Single(sent, value => value);
        Assert.False(await Send());
        Assert.Equal(1, mail.Calls);
        Assert.Equal(address, mail.Recipient);
        Assert.DoesNotContain("guardian@example.invalid", mail.Body);
        Assert.DoesNotContain(oldCode, mail.Body);
        Assert.Contains("https://fastasys.example.invalid/signup/recovery#token=", mail.Body);
        var token = Regex.Match(mail.Body, "#token=([A-F0-9]{64})").Groups[1].Value;
        Assert.Equal(64, token.Length);
        await using (var owner = new ParticipantsDbContext(database.ParticipantsOptions))
        {
            var row = Assert.Single(await owner.CodeRecoveries.ToListAsync(Ct));
            Assert.Equal(ParticipantCodeRecoverySecurity.TokenHash(token), row.TokenHash);
            Assert.NotEqual(token, row.TokenHash);
            Assert.Null(row.ProtectedSnapshot);
            if (mode == "changed") (await owner.Participants.SingleAsync(p => p.Id == target, Ct)).Email = otherAddress;
            if (mode == "annulled") (await owner.Participants.SingleAsync(p => p.Id == target, Ct)).IsAnnulled = true;
            await owner.SaveChangesAsync(Ct);
        }
        if (mode == "expiry") clock.Current = clock.Current.AddMinutes(15);
        if (mode == "rereleased")
        {
            await using var releaseDb = new FastasysDbContext(database.Options);
            var release = await releaseDb.SignupConfigModules.SingleAsync(m => m.Key == SignupPublicRelease.Key, Ct);
            release.Revision++;
            await releaseDb.SaveChangesAsync(Ct);
        }
        if (mode == "stale")
        {
            await using var db = new FastasysDbContext(database.Options);
            db.SignupSubmissions.Add(new SignupSubmission
            {
                Token = new string('z', SignupSubmission.TokenLength),
                ParticipantId = target,
                Language = lang,
                Data = JsonSerializer.Serialize(new { practical = new { email = address } }),
                CreatedAt = clock.Current.UtcDateTime,
                ConfirmedAt = clock.Current.UtcDateTime
            });
            await db.SaveChangesAsync(Ct);
        }
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.GetAsync(redeemPath, Ct)).StatusCode);
        HttpResponseMessage[] outcomes;
        if (mode == "staleConcurrent")
        {
            // Hold the same participant lock used by confirmed edits, publish a newer revision,
            // then let redemption acquire its lock. An unlocked pre-check would authorize the obsolete token.
            await using var edit = new FastasysDbContext(database.Options);
            await using var tx = await edit.Database.BeginTransactionAsync(Ct);
            await edit.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM participants WHERE \"Id\" = {target} FOR UPDATE", Ct);
            edit.SignupSubmissions.Add(new SignupSubmission
            {
                Token = new string('z', SignupSubmission.TokenLength),
                ParticipantId = target,
                Language = lang,
                Data = JsonSerializer.Serialize(new { practical = new { email = address } }),
                CreatedAt = clock.Current.UtcDateTime,
                ConfirmedAt = clock.Current.UtcDateTime
            });
            await edit.SaveChangesAsync(Ct);
            var first = client.PostAsJsonAsync(redeemPath, new { token }, Ct);
            await using var observer = new FastasysDbContext(database.Options);
            var waiting = false;
            for (var attempt = 0; attempt < 100 && !waiting; attempt++)
            {
                waiting = await observer.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname=current_database() AND wait_event_type='Lock' AND query LIKE '%FOR UPDATE%'").SingleAsync(Ct) > 0;
                if (!waiting) await Task.Delay(20, Ct);
            }
            Assert.True(waiting, "Redemption should wait on the participant lock before validating the revision.");
            await tx.CommitAsync(Ct);
            outcomes = [await first, await client.PostAsJsonAsync(redeemPath, new { token }, Ct)];
        }
        else outcomes = await Task.WhenAll(client.PostAsJsonAsync(redeemPath, new { token }, Ct), client.PostAsJsonAsync(redeemPath, new { token }, Ct));
        var success = mode is "success" or "ambiguous" or "late" or "releasedAfterFestival";
        Assert.Equal(success ? 1 : 0, outcomes.Count(result => result.IsSuccessStatusCode));
        Assert.Equal(success ? 1 : 2, outcomes.Count(result => result.StatusCode == HttpStatusCode.BadRequest));
        await using var dbFinal = new FastasysDbContext(database.Options);
        var current = await dbFinal.Participants.AsNoTracking().SingleAsync(p => p.Id == target, Ct);
        Assert.Equal(partnerHash, (await dbFinal.Participants.AsNoTracking().SingleAsync(p => p.Id == partner, Ct)).PasswordHash);
        Assert.Equal(reserveHash, (await dbFinal.Participants.AsNoTracking().SingleAsync(p => p.Id == reserve, Ct)).PasswordHash);
        if (success)
        {
            var result = (await outcomes.Single(o => o.IsSuccessStatusCode).Content.ReadFromJsonAsync<ParticipantCodeRecoveryResult>(Ct))!;
            Assert.Equal(target, result.ParticipantId);
            Assert.NotEqual(oldCode, result.Code);
            Assert.Matches("^[1-9][0-9]{5}$", result.Code);
            Assert.False(BCrypt.Net.BCrypt.Verify(oldCode, current.PasswordHash));
            Assert.True(BCrypt.Net.BCrypt.Verify(result.Code, current.PasswordHash));
            Assert.False((await client.PostAsJsonAsync("/api/signup/load", new { id = target, password = oldCode }, Ct)).IsSuccessStatusCode);
            var recovered = await Load(target, result.Code);
            Assert.NotNull(recovered.PaymentLink);
            Assert.NotEqual(original.PaymentLink, recovered.PaymentLink);
            var links = host.Services.GetRequiredService<PublicPaymentLinks>();
            var submission = await dbFinal.SignupSubmissions.AsNoTracking().SingleAsync(s => s.ParticipantId == target, Ct);
            var otherSubmission = await dbFinal.SignupSubmissions.AsNoTracking().SingleAsync(s => s.ParticipantId == partner, Ct);
            var partnerRecord = await dbFinal.Participants.AsNoTracking().SingleAsync(p => p.Id == partner, Ct);
            PublicPaymentLinks.Ticket Read(string path) => links.Read(Uri.UnescapeDataString(path["/payment#token=".Length..]))!;
            Assert.False(links.Matches(Read(original.PaymentLink!), current, submission));
            Assert.True(links.Matches(Read(recovered.PaymentLink!), current, submission));
            Assert.True(links.Matches(Read(other.PaymentLink!), partnerRecord, otherSubmission));
            Assert.NotNull((await Load(partner, partnerCode)).PaymentLink);
            if (mode == "ambiguous")
            {
                var unambiguous = await client.PostAsJsonAsync("/api/signup/load", new { id = address, password = partnerCode }, Ct);
                Assert.Equal(HttpStatusCode.OK, unambiguous.StatusCode);
                Assert.Equal(partner, (await unambiguous.Content.ReadFromJsonAsync<SignupLoadResponseDto>(Ct))!.Id);
            }
            Assert.Equal(reserve, (await Load(reserve, reserveCode)).Id);
            var quote = await client.PostAsJsonAsync("/api/signup/quote", new { signup = new { }, lang, quoteAccess = original.QuoteAccess }, Ct);
            Assert.False(quote.IsSuccessStatusCode);
            if (mode is "late" or "releasedAfterFestival")
                Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/signup/submit", new { signup = new { }, lang, info = new { id = target, password = result.Code } }, Ct)).StatusCode);
        }
        else Assert.Equal(originalHash, current.PasswordHash);
        if (mode == "expiry")
        {
            Assert.False(await Send());
            await using var owner = new ParticipantsDbContext(database.ParticipantsOptions);
            var expired = Assert.Single(await owner.CodeRecoveries.ToListAsync(Ct));
            Assert.Null(expired.TokenHash);
            Assert.Null(expired.ProtectedSnapshot);
            Assert.Null(expired.CredentialVersion);
        }
        Assert.Equal(0, provider.Calls);
        await using var paymentDb = new PaymentsDbContext(database.PaymentsOptions);
        Assert.Empty(await paymentDb.Payments.ToListAsync(Ct));
        Assert.Empty(await paymentDb.CheckoutJobs.ToListAsync(Ct));
    }
}

public sealed class RecoveryOwnershipPostgresTests
{
    [PostgresFact]
    public async Task RemovingParticipantCascadesRecoveryRecord()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using (var owner = new ParticipantsDbContext(database.ParticipantsOptions))
        {
            var participant = new Fastasys.Modules.Participants.Persistence.Participant { Id = 123, Email = "synthetic@example.invalid", PasswordHash = BCrypt.Net.BCrypt.HashPassword("123456") };
            owner.Participants.Add(participant);
            await owner.SaveChangesAsync(ct);
            owner.CodeRecoveries.Add(new Fastasys.Modules.Participants.Persistence.ParticipantCodeRecovery
            {
                ParticipantId = participant.Id,
                SubmissionId = 1,
                TokenHash = new string('A', 64),
                CredentialVersion = new string('B', 64),
                ProtectedSnapshot = "protected-synthetic",
                ExpiresAt = DateTime.UtcNow.AddMinutes(15)
            });
            await owner.SaveChangesAsync(ct);
            owner.Participants.Remove(participant);
            await owner.SaveChangesAsync(ct);
        }
        await using var read = new ParticipantsDbContext(database.ParticipantsOptions);
        Assert.Empty(await read.CodeRecoveries.ToListAsync(ct));
    }
}
