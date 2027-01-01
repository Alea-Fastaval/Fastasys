using Fastasys.ApiService.Modules.Outlets.Membership;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.Modules.Boardgames.Contracts;
using Fastasys.Modules.Boardgames.Loans;
using Fastasys.Modules.Boardgames.Persistence;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Boardgames;
using Fastasys.ApiService.Modules.Outlets.Contracts;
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
        using var outlets = new OutletsDbContext(new DbContextOptionsBuilder<OutletsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var authService = new AuthService(db, config, new OutletMembershipFacts(outlets, ParticipantModuleTestServices.Resolve<IOutletUsers>(db)));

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
        using var outlets = new OutletsDbContext(new DbContextOptionsBuilder<OutletsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var authService = new AuthService(db, config, new OutletMembershipFacts(outlets, ParticipantModuleTestServices.Resolve<IOutletUsers>(db)));

        var loginResult = await authService.LoginAsync(new LoginDto("admin", "admin123"));
        Assert.NotNull(loginResult);
        Assert.Equal("admin", loginResult.User.Username);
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
        using var outlets = new OutletsDbContext(new DbContextOptionsBuilder<OutletsDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var authService = new AuthService(db, config, new OutletMembershipFacts(outlets, ParticipantModuleTestServices.Resolve<IOutletUsers>(db)));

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
        using var catalog = new BoardgamesDbContext(new DbContextOptionsBuilder<BoardgamesDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        catalog.Boardgames.Add(game);
        await catalog.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.Participants.Add(participant);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var eligibility = ParticipantModuleTestServices.Resolve<IParticipantEligibility>(db);
        var controller = new BoardgamesController(new BoardgameOperations(catalog, ParticipantModuleTestServices.Resolve<IBoardgameBorrowers>(db)), eligibility);
        var checkoutResult = await controller.Checkout(game.Id, new CheckoutBoardgameDto(participant.Id), TestContext.Current.CancellationToken);
        Assert.IsType<OkObjectResult>(checkoutResult);

        var updatedGame = await catalog.Boardgames.FindAsync([game.Id], TestContext.Current.CancellationToken);
        Assert.NotNull(updatedGame);
        Assert.False(updatedGame.IsPresent);

        var returnResult = await controller.Return(game.Id, TestContext.Current.CancellationToken);
        Assert.IsType<OkObjectResult>(returnResult);
        Assert.True(updatedGame.IsPresent);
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

        using var document = System.Text.Json.JsonDocument.Parse(swaggerJson);
        var root = document.RootElement;
        var bearer = root.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
        Assert.Equal("JWT", bearer.GetProperty("bearerFormat").GetString());
        var requirement = Assert.Single(root.GetProperty("security").EnumerateArray());
        Assert.Empty(requirement.GetProperty("Bearer").EnumerateArray());




        var scalarResp = await client.GetAsync("/scalar/v1", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, scalarResp.StatusCode);

        var swaggerResp = await client.GetAsync("/swagger/index.html", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, swaggerResp.StatusCode);

        var rootResp = await client.GetAsync("/", TestContext.Current.CancellationToken);
        Assert.True(rootResp.StatusCode == HttpStatusCode.Found || rootResp.StatusCode == HttpStatusCode.MovedPermanently);
        Assert.Equal("/scalar/v1", rootResp.Headers.Location?.OriginalString);
    }
}
