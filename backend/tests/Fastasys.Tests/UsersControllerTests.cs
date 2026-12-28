using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class UsersControllerTests
{
    private FastasysDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<FastasysDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var context = new FastasysDbContext(options);
        context.Database.EnsureCreated();
        DbSeeder.Seed(context);
        return context;
    }

    [Fact]
    public async Task Create_AddsNewUser_HashedPasswordAndRoles()
    {
        using var db = CreateDbContext();
        var controller = new UsersController(db);


        var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin", TestContext.Current.CancellationToken);

        var createDto = new CreateUserRequestDto(
            Username: "newuser",
            Password: "Password123!",
            Email: "newuser@fastaval.dk",
            FirstName: "New",
            LastName: "User",
            IsActive: true,
            RoleIds: [adminRole.Id]
        );

        var actionResult = await controller.Create(createDto, TestContext.Current.CancellationToken);
        var createdResult = Assert.IsType<CreatedAtActionResult>(actionResult.Result);
        var user = Assert.IsType<UserDto>(createdResult.Value);

        Assert.Equal("newuser", user.Username);
        Assert.Single(user.Roles);
        Assert.Equal("Admin", user.Roles[0].Name);

        // Verify password hash in DB
        var dbUser = await db.Users.FindAsync([user.Id], TestContext.Current.CancellationToken);
        Assert.NotNull(dbUser);
        Assert.True(BCrypt.Net.BCrypt.Verify("Password123!", dbUser.PasswordHash));
    }

    [Fact]
    public async Task Update_UpdatesUserFieldsAndActiveStatus()
    {
        using var db = CreateDbContext();
        var controller = new UsersController(db);

        var person = new User { Username = "ordinary", IsActive = true };
        db.Users.Add(person);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var updateDto = new UpdateUserRequestDto(
            Email: "updatedadmin@fastaval.dk",
            FirstName: "UpdatedAdmin",
            LastName: "SuperUser",
            IsActive: false,
            Password: null,
            RoleIds: new List<int>()
        );

        var actionResult = await controller.Update(person.Id, updateDto, TestContext.Current.CancellationToken);
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var user = Assert.IsType<UserDto>(okResult.Value);

        Assert.Equal("updatedadmin@fastaval.dk", user.Email);
        Assert.Equal("UpdatedAdmin", user.FirstName);
        Assert.False(user.IsActive);
    }

    [Fact]
    public async Task ToggleActive_TogglesStatus()
    {
        using var db = CreateDbContext();
        var controller = new UsersController(db);

        var person = new User { Username = "ordinary", IsActive = true };
        db.Users.Add(person);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.True(person.IsActive);

        var actionResult = await controller.ToggleActive(person.Id, TestContext.Current.CancellationToken);
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var user = Assert.IsType<UserDto>(okResult.Value);

        Assert.False(user.IsActive);
    }


    [Fact]
    public async Task LastAdministratorCannotBeDeactivatedOrDeleted()
    {
        using var db = CreateDbContext();
        var ct = TestContext.Current.CancellationToken;
        var controller = new UsersController(db);
        var admin = await db.Users.SingleAsync(u => u.Username == "admin", ct);
        var toggle = await controller.ToggleActive(admin.Id, ct);
        Assert.IsType<ConflictObjectResult>(toggle.Result);
        Assert.IsType<ConflictObjectResult>(await controller.Delete(admin.Id, ct));
        Assert.True(admin.IsActive);
    }

    [PostgresFact]
    public async Task DeleteRemovesAnUnusedUserButPreservesSupportHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(ct);
        await using var db = new FastasysDbContext(database.Options);
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Admin", ct) ?? new Role { Name = "Admin" };
        var actor = new User { Username = "delete-test-admin", UserRoles = [new UserRole { Role = role }] };
        var used = new User { Username = "support-owner" };
        var unused = new User { Username = "unused-user", UserRoles = [new UserRole { Role = role }] };
        var messageAuthor = new User { Username = "message-author" };
        db.Users.AddRange(actor, used, unused, messageAuthor);
        await db.SaveChangesAsync(ct);
        await using (var communications = new Fastasys.Modules.Communications.Persistence.CommunicationsDbContext(database.CommunicationsOptions))
        {
            communications.Tickets.Add(new Fastasys.Modules.Communications.Persistence.Ticket
            {
                CreatedById = used.Id,
                Title = "Synthetic support request",
                Description = "Keep this history",
                Messages = [new Fastasys.Modules.Communications.Persistence.TicketMessage
                { UserId = messageAuthor.Id, Content = "Keep the reply", CreatedAt = DateTime.UtcNow }]
            });
            await communications.SaveChangesAsync(ct);
        }

        var controller = new UsersController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor.Id.ToString())], "test"))
                }
            }
        };
        Assert.IsType<ConflictObjectResult>(await controller.Delete(actor.Id, ct));
        Assert.IsType<ConflictObjectResult>(await controller.Delete(used.Id, ct));
        db.ChangeTracker.Clear();
        Assert.True(await db.Users.AnyAsync(u => u.Id == used.Id, ct));
        Assert.IsType<ConflictObjectResult>(await controller.Delete(messageAuthor.Id, ct));
        db.ChangeTracker.Clear();
        Assert.True(await db.Users.AnyAsync(u => u.Id == messageAuthor.Id, ct));
        Assert.IsType<NoContentResult>(await controller.Delete(unused.Id, ct));
        Assert.False(await db.Users.AnyAsync(u => u.Id == unused.Id, ct));
        Assert.False(await db.UserRoles.AnyAsync(u => u.UserId == unused.Id, ct));
        await using var verify = new Fastasys.Modules.Communications.Persistence.CommunicationsDbContext(database.CommunicationsOptions);
        Assert.Equal("Keep this history", (await verify.Tickets.AsNoTracking().SingleAsync(t => t.CreatedById == used.Id, ct)).Description);
        Assert.Equal("Keep the reply", (await verify.TicketMessages.AsNoTracking().SingleAsync(m => m.UserId == messageAuthor.Id, ct)).Content);
    }

    [Fact]
    public async Task CreateRole_AddsNewRole_WithAssignedPrivileges()
    {
        using var db = CreateDbContext();
        var controller = new UsersController(db);

        var usersViewPriv = await db.Privileges.FirstAsync(p => p.Key == "users_view", TestContext.Current.CancellationToken);

        var createDto = new CreateRoleRequestDto(
            Name: "GM Manager",
            Description: "Manages GM schedules and activities",
            PrivilegeIds: new List<int> { usersViewPriv.Id }
        );

        var actionResult = await controller.CreateRole(createDto);
        var okResult = Assert.IsType<OkObjectResult>(actionResult.Result);
        var role = Assert.IsType<RoleDto>(okResult.Value);

        Assert.Equal("GM Manager", role.Name);
        Assert.Single(role.Privileges);
        Assert.Equal("users_view", role.Privileges[0].Key);
    }

    [Fact]
    public async Task DeleteRole_PreventsAdminDeletion()
    {
        using var db = CreateDbContext();
        var controller = new UsersController(db);

        var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin", TestContext.Current.CancellationToken);

        var actionResult = await controller.DeleteRole(adminRole.Id);
        Assert.IsType<BadRequestObjectResult>(actionResult);
    }
}
