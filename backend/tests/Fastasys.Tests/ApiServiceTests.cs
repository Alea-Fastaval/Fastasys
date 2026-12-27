using Fastasys.ApiService.Modules.Communications.Support;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Boardgames;
using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.ApiService.Modules.Payments.Mock;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Fastasys.Tests;

public class ApiServiceTests
{
    private FastasysDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var context = new FastasysDbContext(options);
        context.Database.EnsureCreated();
        return context;
    }

    [Fact]
    public async Task AuthService_Login_ValidCredentials_ReturnsToken()
    {
        using var db = CreateDbContext();
        var user = new User
        {
            Username = "testuser",
            PasswordHash = "password123",
            Email = "test@example.com",
            FirstName = "Test",
            LastName = "User",
            IsActive = true
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var authService = new AuthService(db, config, ParticipantModuleTestServices.Resolve<IOutletMembershipFacts>(db));

        var result = await authService.LoginAsync(new LoginDto("testuser", "password123"));

        Assert.NotNull(result);
        Assert.NotEmpty(result.Token);
        Assert.Equal("testuser", result.User.Username);
    }

    [Fact]
    public async Task DbSeeder_SeedsAdminUser_EvenIfDatabaseNotEmpty()
    {
        using var db = CreateDbContext();

        // Simulate database that has another existing user
        db.Users.Add(new User
        {
            Username = "otheruser",
            PasswordHash = "hash",
            Email = "other@example.com",
            FirstName = "Other",
            LastName = "User",
            IsActive = true
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // Run Seeder
        DbSeeder.Seed(db);

        // Verify admin user was created
        var admin = await db.Users.FirstOrDefaultAsync(u => u.Username == "admin", TestContext.Current.CancellationToken);
        Assert.NotNull(admin);
        Assert.True(admin.IsActive);

        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var authService = new AuthService(db, config, ParticipantModuleTestServices.Resolve<IOutletMembershipFacts>(db));

        var loginResult = await authService.LoginAsync(new LoginDto("admin", "admin123"));
        Assert.NotNull(loginResult);
        Assert.Equal("admin", loginResult.User.Username);
    }

    [Fact]
    public async Task PaymentsController_CreatePayment_ReturnsTransactionId()
    {
        using var db = CreateDbContext();
        var participant = new Participant { FirstName = "Alice", LastName = "Wonder" };
        db.Participants.Add(participant);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var mockPaymentService = new MockPaymentService(Microsoft.Extensions.Logging.Abstractions.NullLogger<MockPaymentService>.Instance);
        var controller = new PaymentsController(db, mockPaymentService);
        var result = await controller.CreatePayment(new CreatePaymentRequestDto(participant.Id, 250.00m));

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.NotNull(okResult.Value);
    }

    [Fact]
    public async Task AuthService_Login_LegacyMd5Password_UpgradesToBCrypt()
    {
        using var db = CreateDbContext();

        // Compute MD5 of "legacy123"
        using var md5 = System.Security.Cryptography.MD5.Create();
        var bytes = System.Text.Encoding.UTF8.GetBytes("legacy123");
        var md5Hash = Convert.ToHexString(md5.ComputeHash(bytes)).ToLowerInvariant();

        var user = new User
        {
            Username = "legacyuser",
            PasswordHash = md5Hash,
            Email = "legacy@example.com",
            FirstName = "Legacy",
            LastName = "User",
            IsActive = true
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        var authService = new AuthService(db, config, ParticipantModuleTestServices.Resolve<IOutletMembershipFacts>(db));

        var response = await authService.LoginAsync(new LoginDto("legacyuser", "legacy123"));

        Assert.NotNull(response);
        var updatedUser = await db.Users.FindAsync([user.Id], TestContext.Current.CancellationToken);
        Assert.NotNull(updatedUser);
        Assert.StartsWith("$2", updatedUser.PasswordHash); // Hash successfully upgraded to BCrypt!
    }

    [Fact]
    public async Task BoardgamesController_CheckoutAndReturn_UpdatesStatus()
    {
        using var db = CreateDbContext();
        var game = new Boardgame { Title = "Catan", IsPresent = true, Barcode = "BG001" };
        var participant = new Participant { FirstName = "Bob", LastName = "Builder" };
        db.Boardgames.Add(game);
        db.Participants.Add(participant);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var controller = new BoardgamesController(db, ParticipantModuleTestServices.Resolve<IParticipantEligibility>(db));
        var checkoutResult = await controller.Checkout(game.Id, new CheckoutBoardgameDto(participant.Id), TestContext.Current.CancellationToken);
        Assert.IsType<OkObjectResult>(checkoutResult);

        var updatedGame = await db.Boardgames.FindAsync([game.Id], TestContext.Current.CancellationToken);
        Assert.NotNull(updatedGame);
        Assert.False(updatedGame.IsPresent);

        var returnResult = await controller.Return(game.Id);
        Assert.IsType<OkObjectResult>(returnResult);
        Assert.True(updatedGame.IsPresent);
    }

    [Fact]
    public async Task TicketsController_CreateTicket_AddsTicket()
    {
        using var db = CreateDbContext();
        var user = new User { Username = "ticketuser", PasswordHash = "hash", Email = "u@test.com", FirstName = "U", LastName = "S" };
        db.Users.Add(user);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var controller = new TicketsController(db);
        var result = await controller.CreateTicket(new CreateTicketDto("Need Help", "I lost my badge", user.Id));

        Assert.IsType<OkObjectResult>(result);
        var ticket = Assert.Single(db.Tickets);
        Assert.Equal(user.Id, ticket.CreatedById);
        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.IsType<NotFoundObjectResult>(await controller.CreateTicket(new("Missing user", "Unavailable", -1)));
        Assert.IsType<NotFoundObjectResult>(await controller.AddMessage(-1, new(user.Id, "Invalid")));
        Assert.Empty(db.TicketMessages);
        Assert.IsType<OkObjectResult>(await controller.AddMessage(ticket.Id, new(user.Id, "Follow-up")));
        var message = Assert.Single(db.TicketMessages);
        Assert.Equal(user.Id, message.UserId);
        Assert.Equal(ticket.Id, message.TicketId);
        Assert.Equal("Follow-up", message.Content);
        Assert.Single(db.Tickets);
    }

    [Fact]
    public async Task OpenApi_Scalar_And_SwaggerUI_Endpoints_ReturnSuccess()
    {
        await using var factory = new TestWebApplicationFactory();

        var client = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var swaggerJsonResp = await client.GetAsync("/swagger/v1/swagger.json", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, swaggerJsonResp.StatusCode);
        var swaggerJson = await swaggerJsonResp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("/api/Participants", swaggerJson);
        Assert.Contains("/api/Auth/login", swaggerJson);

        Assert.Contains("/api/Activities", swaggerJson);




        var scalarResp = await client.GetAsync("/scalar/v1", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, scalarResp.StatusCode);

        var swaggerResp = await client.GetAsync("/swagger/index.html", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, swaggerResp.StatusCode);

        var rootResp = await client.GetAsync("/", TestContext.Current.CancellationToken);
        Assert.True(rootResp.StatusCode == HttpStatusCode.Found || rootResp.StatusCode == HttpStatusCode.MovedPermanently);
        Assert.Equal("/scalar/v1", rootResp.Headers.Location?.OriginalString);
    }
}
