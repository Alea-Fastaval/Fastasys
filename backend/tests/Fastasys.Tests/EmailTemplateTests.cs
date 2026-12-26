using System.Net.Http.Headers;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public sealed class EmailTemplateTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Url = "/api/management/email-templates";
    private const string Payment = Url + "/payment-confirmation";
    private const string EditPrivilege = "email_template_edit";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task ProductionMigrationRegistersViewPrivilegeWithoutAssigningIt()
    {
        await using var testDb = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(testDb.Options);
        await db.Database.MigrateAsync(Ct);

        var right = await db.Privileges.SingleAsync(x => x.Key == "email_template_view", Ct);
        Assert.False(await db.RolePrivileges.AnyAsync(grant => grant.PrivilegeId == right.Id, Ct));
    }

    [Fact]
    public async Task DeniesAnonymousAndNonEditorsForAllEndpoints()
    {
        using var anonymous = factory.CreateClient();
        using var nonEditor = await ClientAsync("send_participant_email_edit");
        foreach (
            var (client, expected) in new[]
            {
                (anonymous, HttpStatusCode.Unauthorized),
                (nonEditor, HttpStatusCode.Forbidden),
            }
        )
        {
            Assert.Equal(expected, (await client.GetAsync(Url, Ct)).StatusCode);
            Assert.Equal(expected, (await client.GetAsync(Payment + "/en", Ct)).StatusCode);
            Assert.Equal(
                expected,
                (
                    await client.PutAsJsonAsync(
                        Payment + "/en",
                        new
                        {
                            subject = "Test",
                            body = "Test",
                            revision = 0,
                        },
                        Ct
                    )
                ).StatusCode
            );
            Assert.Equal(
                expected,
                (
                    await client.PostAsJsonAsync(Payment + "/en/preview", new { subject = "Test", body = "Test" }, Ct)
                ).StatusCode
            );
        }
    }

    [Fact]
    public async Task ReaderCanViewTemplatesButCannotUpdateOrSubmitDraftPreviews()
    {
        using var client = await ClientAsync("email_template_view");
        var catalog = await client.GetFromJsonAsync<EmailTemplateSummary[]>(Url, Ct);
        Assert.NotEmpty(catalog!);
        var detail = await client.GetFromJsonAsync<EmailTemplateDetail>(Payment + "/en", Ct);
        Assert.NotNull(detail);
        var input = new { subject = detail.Subject, body = detail.Body, revision = detail.Revision };
        using var update = await client.PutAsJsonAsync(Payment + "/en", input, Ct);
        using var preview = await client.PostAsJsonAsync(Payment + "/en/preview", input, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, preview.StatusCode);
    }

    [Fact]
    public async Task CatalogIncludesBothLocalesAndHistoricalEntriesWithSyntheticExamples()
    {
        using var client = await ClientAsync(EditPrivilege);
        var catalog = await client.GetFromJsonAsync<EmailTemplateSummary[]>(Url, Ct);
        Assert.NotNull(catalog);
        Assert.Equal(18, catalog!.Length);
        Assert.All(catalog, item => Assert.Equal(["da", "en"], item.Languages));
        Assert.Contains(catalog, item => item.Key == "historical-passcode-fix" && item.SourceStatus == "reference");
        Assert.Contains(catalog, item => item.Key == "photo-upload-reminder" && item.SourceStatus == "ported");

        var signup = await client.GetFromJsonAsync<EmailTemplateDetail>(Url + "/signup-confirmation/da", Ct);
        Assert.NotNull(signup);
        Assert.Equal(0, signup.Revision);
        Assert.Contains("{{participantId}}", signup.Body);
        Assert.Contains(
            "participant/sendsignupemail.phtml",
            signup.SourcePaths.Select(p => p.Replace("include/templates/", ""))
        );
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Payment + "/sv", Ct)).StatusCode);
    }

    [Fact]
    public async Task PreviewRendersSampleTextWithoutSavingOrUsingParticipantData()
    {
        using var client = await ClientAsync(EditPrivilege);
        var result = await client.PostAsJsonAsync(
            Payment + "/da/preview",
            new { subject = "På forhånd tak", body = "<b>{{firstName}}</b>, betalingen var {{amount}} kr." },
            Ct
        );
        result.EnsureSuccessStatusCode();
        var preview = await result.Content.ReadFromJsonAsync<EmailTemplateText>(cancellationToken: Ct);
        Assert.NotNull(preview);
        Assert.Equal("<b>Alex Example</b>, betalingen var 500 kr.", preview.Body);
        Assert.Equal(0, (await client.GetFromJsonAsync<EmailTemplateDetail>(Payment + "/da", Ct))!.Revision);
    }

    [Fact]
    public async Task StandardConfirmationPreviewUsesFictionalInternalPaymentLinkInBothLanguages()
    {
        using var client = await ClientAsync(EditPrivilege);
        foreach (var language in new[] { "da", "en" })
        {
            var url = Url + "/signup-confirmation/" + language;
            var detail = await client.GetFromJsonAsync<EmailTemplateDetail>(url, Ct);
            Assert.NotNull(detail);
            using var response = await client.PostAsJsonAsync(
                url + "/preview",
                new { subject = detail.Subject, body = detail.Body },
                Ct
            );
            response.EnsureSuccessStatusCode();
            var preview = await response.Content.ReadFromJsonAsync<EmailTemplateText>(cancellationToken: Ct);
            Assert.NotNull(preview);
            Assert.Contains("https://fastaval.example.invalid/payment#token=EXAMPLE_ONLY", preview.Body);
            Assert.Equal(0, detail.Revision);
        }
    }

    [Fact]
    public async Task SeparateLocalesPersistAndConcurrentRevisionCannotBeOverwritten()
    {
        using var client = await ClientAsync(EditPrivilege);
        const string url = Url + "/payment-confirmation/en";
        var first = await client.PutAsJsonAsync(
            url,
            new
            {
                subject = "Revised receipt",
                body = "Thank you {{firstName}}. We received {{amount}} DKK.",
                revision = 0,
            },
            Ct
        );
        first.EnsureSuccessStatusCode();
        Assert.Equal(1, (await first.Content.ReadFromJsonAsync<EmailTemplateDetail>(cancellationToken: Ct))!.Revision);

        using var secondClient = await ClientAsync(EditPrivilege);
        var persisted = await secondClient.GetFromJsonAsync<EmailTemplateDetail>(url, Ct);
        Assert.Equal("Revised receipt", persisted!.Subject);
        var conflict = await secondClient.PutAsJsonAsync(
            url,
            new
            {
                subject = "Stale edit",
                body = "Hello {{firstName}}. Amount {{amount}}.",
                revision = 0,
            },
            Ct
        );
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(
            "revision_conflict",
            (await conflict.Content.ReadFromJsonAsync<EmailTemplateValidationError>(cancellationToken: Ct))!.Code
        );

        var second = await secondClient.PutAsJsonAsync(
            url,
            new
            {
                subject = "Second edit",
                body = "Hello {{firstName}}. Amount {{amount}}.",
                revision = 1,
            },
            Ct
        );
        second.EnsureSuccessStatusCode();
        Assert.Equal(2, (await second.Content.ReadFromJsonAsync<EmailTemplateDetail>(cancellationToken: Ct))!.Revision);
        Assert.Equal(0, (await client.GetFromJsonAsync<EmailTemplateDetail>(Payment + "/da", Ct))!.Revision);
    }

    [Theory]
    [InlineData("First\r\nBcc: other@example.invalid", "{{firstName}} {{amount}}", "invalid_subject")]
    [InlineData("{{firstName}}", "{{amount}}", "invalid_subject")]
    [InlineData("Payment", "{{firstName}} {{amount}} {{unrecognized}}", "invalid_placeholder")]
    [InlineData("Payment", "{{firstName}} {{amount", "invalid_placeholder")]
    [InlineData("Payment", "{{firstName}}", "missing_placeholder")]
    [InlineData("Payment", "", "invalid_body")]
    public async Task RejectsInvalidPreviewAndSave(string subject, string body, string expectedCode)
    {
        using var client = await ClientAsync(EditPrivilege);
        using var save = await client.PutAsJsonAsync(
            Payment + "/en",
            new
            {
                subject,
                body,
                revision = 0,
            },
            Ct
        );
        using var preview = await client.PostAsJsonAsync(Payment + "/en/preview", new { subject, body }, Ct);
        foreach (var response in new[] { save, preview })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await response.Content.ReadFromJsonAsync<EmailTemplateValidationError>(cancellationToken: Ct);
            Assert.Equal(expectedCode, error!.Code);
        }
    }

    [PostgresFact]
    public async Task MigrationMakesPrivilegeAssignableAndPersistsIndependentTemplateRevisions()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using (var db = new FastasysDbContext(database.Options))
        {
            await db.Database.MigrateAsync(Ct);
            Assert.Single(await db.Privileges.Where(p => p.Key == EditPrivilege).ToListAsync(Ct));
            Assert.False(await db.RolePrivileges.AnyAsync(r => r.Privilege.Key == EditPrivilege, Ct));
            var controller = new EmailTemplatesController(db);
            var result = await controller.Update(
                "payment-confirmation",
                "en",
                new("PostgreSQL receipt", "{{firstName}} {{amount}}", 0),
                Ct
            );
            Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(result.Result);
        }

        await using var fresh = new FastasysDbContext(database.Options);
        var saved = await fresh.EmailTemplateOverrides.SingleAsync(Ct);
        Assert.Equal("PostgreSQL receipt", saved.Subject);
        Assert.Equal(1, saved.Revision);
        Assert.Equal("en", saved.Language);
    }

    private async Task<HttpClient> ClientAsync(string privilege)
    {
        var username = $"email-template-{Guid.NewGuid():N}";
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
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("test-only-password", workFactor: 4),
            IsActive = true,
        };
        user.UserRoles.Add(new UserRole { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var auth = await scope
            .ServiceProvider.GetRequiredService<IAuthService>()
            .LoginAsync(new(username, "test-only-password"));
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }
}
