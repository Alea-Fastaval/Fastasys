using Fastasys.ApiService.Modules.Outlets.Contracts;
using Fastasys.Modules.Outlets;
using Fastasys.Modules.Outlets.Persistence;
using Fastasys.ApiService.Modules.Outlets;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

public class SalesOutletsTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Url = "/api/sales-outlets";
    private const string PreviousMigration = "20261211224139_ScheduleSignupOpeningByCopenhagenTime";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OutletMembershipScopesEveryReadAndWriteAndCanBeRevokedImmediately()
    {
        var (admin, _) = await Login(admin: true);
        var (manager, managerId) = await Login();
        var (viewer, viewerId) = await Login();
        var (outsider, _) = await Login(legacyShopPrivilege: true);
        using var users = new Clients(admin, manager, viewer, outsider);
        using var anon = factory.CreateClient();
        using var anonymousResponse = await anon.GetAsync(Url, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        var a = await CreateOutlet(admin, "Kiosk");
        var b = await CreateOutlet(admin, "Bar");
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(Url, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"{Url}/{a.Id}/members", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.PutAsJsonAsync($"{Url}/{a.Id}/members/{viewerId}", new { role = "Manager" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync(Url, new { a.Name }, Ct)).StatusCode);

        await SetMember(admin, a.Id, managerId, "Manager");
        await SetMember(admin, a.Id, viewerId, "Viewer");
        var shown = Assert.Single((await manager.GetFromJsonAsync<SalesOutletDto[]>(Url, Ct))!);
        Assert.Equal(a.Id, shown.Id);
        Assert.True(shown.CanManageProducts);
        Assert.False(shown.CanManageMembers);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync($"{Url}/{a.Id}/member-candidates", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{Url}/{b.Id}/products", Ct)).StatusCode);

        await SetMember(admin, b.Id, managerId, "Viewer");
        var managerPrivileges = await Privileges(manager);
        Assert.Contains("sales_outlet_view", managerPrivileges);
        Assert.Contains("sales_outlet_edit", managerPrivileges);
        var viewerPrivileges = await Privileges(viewer);
        Assert.Contains("sales_outlet_view", viewerPrivileges);
        Assert.DoesNotContain("sales_outlet_edit", viewerPrivileges);
        var shownOutlets = await manager.GetFromJsonAsync<SalesOutletDto[]>(Url, Ct);
        Assert.NotNull(shownOutlets);
        Assert.Contains(shownOutlets, outlet => outlet.Id == b.Id && !outlet.CanManageProducts);

        using var previewResponse = await admin.PostAsJsonAsync($"/api/admin/access-preview/{managerId}", new { }, Ct);
        previewResponse.EnsureSuccessStatusCode();
        var preview = await previewResponse.Content.ReadFromJsonAsync<AccessPreviewSession>(Ct);
        Assert.NotNull(preview);
        Assert.Contains("sales_outlet_edit", preview.User.Privileges);
        Assert.DoesNotContain("Admin", preview.User.Roles);

        var bProduct = await CreateProduct(admin, b.Id, price: 42, stock: 5);
        var aProduct = await CreateProduct(manager, a.Id, price: 18.5m);
        Assert.Equal(a.Id, aProduct.OutletId);
        Assert.Null(aProduct.Stock);
        Assert.Equal("L001", aProduct.Sku);
        var viewerCatalog = await viewer.GetFromJsonAsync<SalesOutletProductDto[]>($"{Url}/{a.Id}/products", Ct);
        Assert.Equal(aProduct.Id, Assert.Single(viewerCatalog!).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync($"{Url}/{a.Id}/products", new { name = "No", price = 3 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.DeleteAsync($"{Url}/{a.Id}/products/{aProduct.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.PutAsJsonAsync($"{Url}/{a.Id}/products/{bProduct.Id}", new { name = "No", price = 3 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.DeleteAsync($"{Url}/{a.Id}/products/{bProduct.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"{Url}/{b.Id}/products", new { name = "No", price = 3 }, Ct)).StatusCode);

        await SetMember(admin, a.Id, managerId, "Viewer");
        Assert.DoesNotContain("sales_outlet_edit", await Privileges(manager));
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.DeleteAsync($"{Url}/{a.Id}/products/{aProduct.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Url}/{a.Id}/members/{managerId}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync($"{Url}/{a.Id}/products", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"{Url}/{a.Id}/products", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Url}/{b.Id}/members/{managerId}", Ct)).StatusCode);
        Assert.DoesNotContain("sales_outlet_view", await Privileges(manager));
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(Url, Ct)).StatusCode);
    }

    [Fact]
    public async Task GlobalOutletEditDoesNotPromoteAViewerOrRevealUnassignedOutlets()
    {
        var (admin, _) = await Login(admin: true);
        var (editor, editorId) = await Login(outletPrivilege: "sales_outlet_edit");
        using var users = new Clients(admin, editor);
        var a = await CreateOutlet(admin, "Assigned");
        var b = await CreateOutlet(admin, "Unassigned");
        Assert.Contains("sales_outlet_edit", await Privileges(editor));
        Assert.Empty((await editor.GetFromJsonAsync<SalesOutletDto[]>(Url, Ct))!);

        await SetMember(admin, a.Id, editorId, "Viewer");
        var visible = Assert.Single((await editor.GetFromJsonAsync<SalesOutletDto[]>(Url, Ct))!);
        Assert.Equal(a.Id, visible.Id);
        Assert.False(visible.CanManageProducts);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await editor.PostAsJsonAsync($"{Url}/{a.Id}/products", new { name = "No", price = 3 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.GetAsync($"{Url}/{b.Id}/products", Ct)).StatusCode);
    }

    [Fact]
    public async Task ActiveAdminStateAndMembershipManagementUseCurrentDatabaseState()
    {
        var (admin, id) = await Login(admin: true);
        var (candidate, candidateId) = await Login();
        using var users = new Clients(admin, candidate);
        var outlet = await CreateOutlet(admin, "Tickets");
        var candidates = await admin.GetFromJsonAsync<SalesOutletCandidateDto[]>($"{Url}/{outlet.Id}/member-candidates", Ct);
        Assert.Contains(candidates!, user => user.UserId == candidateId);
        using var json = await admin.GetFromJsonAsync<JsonDocument>($"{Url}/{outlet.Id}/member-candidates", Ct);
        Assert.All(json!.RootElement.EnumerateArray(), row =>
            Assert.Equal(new[] { "displayName", "userId", "username" }, row.EnumerateObject().Select(prop => prop.Name).Order()));

        await SetMember(admin, outlet.Id, candidateId, "Manager");
        candidates = await admin.GetFromJsonAsync<SalesOutletCandidateDto[]>($"{Url}/{outlet.Id}/member-candidates", Ct);
        Assert.DoesNotContain(candidates!, user => user.UserId == candidateId);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(
            $"{Url}/{outlet.Id}/members/{candidateId}", new { role = "Admin" }, Ct)).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var u = await db.Users.Include(user => user.UserRoles).SingleAsync(user => user.Id == id, Ct);
        db.RemoveRange(u.UserRoles);
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsJsonAsync($"{Url}/{outlet.Id}", new { outlet.Name, isActive = false }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"{Url}/{outlet.Id}/members", Ct)).StatusCode);

        var person = await db.Users.SingleAsync(user => user.Id == candidateId, Ct);
        person.IsActive = false;
        await db.SaveChangesAsync(Ct);
        Assert.Equal(HttpStatusCode.Forbidden, (await candidate.GetAsync($"{Url}/{outlet.Id}/products", Ct)).StatusCode);
    }

    [Fact]
    public async Task ArchivePreservesRecordedStockAndSalesAndLegacyCheckoutWritesNothing()
    {
        var (admin, _) = await Login(admin: true);
        using (admin)
        {
            var outlet = await CreateOutlet(admin, "Stock");
            var product = await CreateProduct(admin, outlet.Id, price: 15, stock: 0);
            Assert.Equal(0, product.Stock);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            var outlets = scope.ServiceProvider.GetRequiredService<OutletsDbContext>();
            var sale = new Sale { ProductId = product.Id, Quantity = 1, TotalAmount = 29m };
            outlets.Sales.Add(sale);
            await outlets.SaveChangesAsync(Ct);

            using var edited = await admin.PutAsJsonAsync($"{Url}/{outlet.Id}/products/{product.Id}",
                new { name = "New name", description = "New details", price = 19, stock = 400, sku = "l001" }, Ct);
            edited.EnsureSuccessStatusCode();
            var editedProduct = (await edited.Content.ReadFromJsonAsync<SalesOutletProductDto>(Ct))!;
            Assert.Equal(19, editedProduct.Price);
            Assert.Equal(0, editedProduct.Stock);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"{Url}/{outlet.Id}/products/{product.Id}", Ct)).StatusCode);
            Assert.Empty((await admin.GetFromJsonAsync<SalesOutletProductDto[]>($"{Url}/{outlet.Id}/products", Ct))!);
            var retained = Assert.Single((await admin.GetFromJsonAsync<SalesOutletProductDto[]>($"{Url}/{outlet.Id}/products?includeArchived=true", Ct))!);
            Assert.False(retained.IsActive);

            using var noClient = factory.CreateClient();
            foreach (var legacy in new[] { "products", "sales" })
            {
                using var gone = await noClient.GetAsync($"/api/shop/{legacy}", Ct);
                Assert.Equal(HttpStatusCode.Gone, gone.StatusCode);
            }
            using var retiredOrder = await admin.PostAsJsonAsync("/api/shop/orders", new { productId = product.Id, quantity = 1 }, Ct);
            Assert.Equal(HttpStatusCode.Gone, retiredOrder.StatusCode);
            var originalSale = Assert.Single(await outlets.Sales.AsNoTracking().Where(s => s.ProductId == product.Id).ToListAsync(Ct));
            Assert.Equal(29, originalSale.TotalAmount);
            Assert.Equal(1, originalSale.Quantity);
            Assert.Null(originalSale.ParticipantId);
        }
    }

    [PostgresFact]
    public async Task EmptyMigrationDoesNotFabricateOutletsProductsMembersOrSales()
    {
        await using var self = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(self.Options);
        await using var outlets = new OutletsDbContext(self.OutletsOptions);
        await db.Database.MigrateAsync(Ct);
        await outlets.Database.MigrateAsync(Ct);
        Assert.False(await outlets.SalesOutlets.AnyAsync(Ct));
        Assert.False(await outlets.SalesOutletMembers.AnyAsync(Ct));
        Assert.False(await outlets.Products.AnyAsync(Ct));
        Assert.False(await outlets.Sales.AnyAsync(Ct));
    }

    [PostgresFact]
    public async Task MigrationPreservesExistingCatalogAndHistoricalSalesAndNewSkuIsScoped()
    {
        await using var self = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(self.Options);
        await using var outlets = new OutletsDbContext(self.OutletsOptions);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, Ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Products" ("Name", "Description", "Price", "Stock", "Category", "IsActive")
            VALUES ('Legacy product', 'Old shelf', 25.55, 17, 'Old category', FALSE);

            INSERT INTO "Sales" ("ProductId", "Quantity", "TotalAmount", "SaleDate")
            SELECT "Id", 2, 19.95, '2026-03-30 20:00:00+00'
            FROM "Products" WHERE "Name" = 'Legacy product';
            """,
            Ct
        );
        await db.Database.MigrateAsync(Ct);
        await outlets.Database.MigrateAsync(Ct);

        var outlet = await outlets.SalesOutlets.AsNoTracking().SingleAsync(Ct);
        Assert.Equal("Kiosk", outlet.Name);
        var legacy = await outlets.Products.AsNoTracking().SingleAsync(Ct);
        var oldSale = await outlets.Sales.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(outlet.Id, legacy.OutletId);
        Assert.Equal(legacy.Id, oldSale.ProductId);
        Assert.Equal("Old shelf", legacy.Description);
        Assert.Equal("Old category", legacy.Category);
        Assert.Equal(25.55m, legacy.Price);
        Assert.False(legacy.IsActive);
        Assert.Equal(17, legacy.Stock);
        Assert.Null(legacy.Sku);
        Assert.Equal(19.95m, oldSale.TotalAmount);
        Assert.Equal(2, oldSale.Quantity);
        Assert.Equal(new DateTime(2026, 3, 30, 20, 0, 0, DateTimeKind.Utc), oldSale.SaleDate);
        Assert.Null(oldSale.ParticipantId);
        Assert.False(await outlets.SalesOutletMembers.AnyAsync(Ct));

        // Rollback is safe while the outlet has no added configuration.
        await outlets.GetService<IMigrator>().MigrateAsync("0", Ct);
        await migrator.MigrateAsync(PreviousMigration, Ct);
        await db.Database.MigrateAsync(Ct);
        await outlets.Database.MigrateAsync(Ct);
        Assert.Equal(legacy.Id, (await outlets.Products.AsNoTracking().SingleAsync(Ct)).Id);
        Assert.Equal(oldSale.Id, (await outlets.Sales.AsNoTracking().SingleAsync(Ct)).Id);

        var updatedOutlet = await outlets.SalesOutlets.SingleAsync(Ct);
        var newOutlet = new SalesOutlet { Name = "Bar", NormalizedName = "BAR" };
        outlets.Products.AddRange(
            new Product { Name = "New kiosk item", Outlet = updatedOutlet, Sku = "SHARED", Stock = 0 },
            new Product { Name = "New bar item", Outlet = newOutlet, Sku = "SHARED", Stock = null });
        await outlets.SaveChangesAsync(Ct);
        Assert.Equal(2, await outlets.Products.CountAsync(item => item.Sku == "SHARED", Ct));
        var newBarItem = await outlets.Products.AsNoTracking().SingleAsync(item => item.OutletId == newOutlet.Id, Ct);
        Assert.Null(newBarItem.Stock);
        var manager = new User { Username = "pg-sales-test-manager", IsActive = true };
        db.Users.Add(manager);
        await db.SaveChangesAsync(Ct);
        outlets.SalesOutletMembers.Add(new SalesOutletMember { UserId = manager.Id, Outlet = newOutlet, Role = SalesOutletRole.Manager });
        await outlets.SaveChangesAsync(Ct);
        var actor = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, manager.Id.ToString())], "Synthetic test"));
        var controller = new SalesOutletsController(db, new OutletOperations(outlets, ParticipantModuleTestServices.Resolve<IOutletUsers>(db), NullLogger<OutletOperations>.Instance))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = actor } },
        };
        var outletList = Assert.IsType<OkObjectResult>((await controller.List(Ct)).Result).Value;
        var visible = Assert.Single(Assert.IsAssignableFrom<IEnumerable<SalesOutletDto>>(outletList));
        Assert.Equal(newOutlet.Id, visible.Id);
        Assert.True(visible.CanManageProducts);
        Assert.IsType<NotFoundResult>((await controller.Get(updatedOutlet.Id, Ct)).Result);
        Assert.IsType<OkObjectResult>((await controller.Get(newOutlet.Id, Ct)).Result);
        var catalog = Assert.IsType<OkObjectResult>((await controller.Products(newOutlet.Id, false, Ct)).Result).Value;
        Assert.Equal(newBarItem.Id, Assert.Single(Assert.IsAssignableFrom<IEnumerable<SalesOutletProductDto>>(catalog)).Id);

        var duplicate = await controller.CreateProduct(newOutlet.Id,
            new CreateSalesOutletProduct("Duplicate", null, 2m, null, Sku: "shared"), Ct);
        Assert.IsType<ConflictObjectResult>(duplicate.Result);
    }

    [PostgresFact]
    public async Task AdoptionAndRollbackPreserveTableAndForeignKeys()
    {
        const string previous = "20261228140043_TransferCommunicationsOwnership";
        await using var self = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new FastasysDbContext(self.Options);
        await using var outlets = new OutletsDbContext(self.OutletsOptions);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(previous, Ct);

        var user = new User { Username = "owner" };
        var participant = new Participant { FirstName = "Buyer" };
        user.Id = await PostgresTestDatabase.InsertLegacyUserAsync(db, user, Ct);
        db.Participants.Add(participant);
        await db.SaveChangesAsync(Ct);
        var shop = new SalesOutlet { Name = "Bar", NormalizedName = "BAR" };
        outlets.SalesOutletMembers.Add(new SalesOutletMember { Outlet = shop, UserId = user.Id, Role = SalesOutletRole.Manager });
        var sale = new Sale { Product = new Product { Name = "Tea", Outlet = shop }, ParticipantId = participant.Id, TotalAmount = 25m };
        outlets.Sales.Add(sale);
        await outlets.SaveChangesAsync(Ct);
        var table = await SaleTableId();

        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => outlets.Database.MigrateAsync(Ct));
        await db.Database.MigrateAsync(Ct);
        await outlets.Database.MigrateAsync(Ct);
        await AssertPreserved();
        await outlets.GetService<IMigrator>().MigrateAsync("0", Ct);
        await migrator.MigrateAsync(previous, Ct);
        await AssertPreserved();
        await db.Database.MigrateAsync(Ct);
        await outlets.Database.MigrateAsync(Ct);
        await AssertPreserved();

        // The user-owned principal remains protected by the original cascading PostgreSQL FK.
        db.Users.Remove(user);
        await db.SaveChangesAsync(Ct);
        Assert.Empty(await outlets.SalesOutletMembers.AsNoTracking().ToListAsync(Ct));

        async Task<long> SaleTableId() => await db.Database.SqlQueryRaw<long>(
            """SELECT '"Sales"'::regclass::oid::bigint AS "Value" """).SingleAsync(Ct);

        async Task AssertPreserved()
        {
            Assert.Equal(table, await SaleTableId());
            var retained = await outlets.Sales.AsNoTracking().SingleAsync(Ct);
            Assert.Equal(sale.Id, retained.Id);
            Assert.Equal(participant.Id, retained.ParticipantId);
            Assert.Equal(25m, retained.TotalAmount);
            Assert.Equal(user.Id, (await outlets.SalesOutletMembers.AsNoTracking().SingleAsync(Ct)).UserId);
        }
    }

    private static async Task<string[]> Privileges(HttpClient client)
    {
        var current = await client.GetFromJsonAsync<JsonElement>("/api/auth/me", Ct);
        return current.GetProperty("privileges").Deserialize<string[]>()!;
    }

    private static async Task<SalesOutletDto> CreateOutlet(HttpClient client, string label)
    {
        using var response = await client.PostAsJsonAsync(Url, new { name = $"{label} {Guid.NewGuid():N}" }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SalesOutletDto>(Ct))!;
    }

    private static async Task SetMember(HttpClient admin, int outlet, int userId, string role)
    {
        using var response = await admin.PutAsJsonAsync($"{Url}/{outlet}/members/{userId}", new { role }, Ct);
        response.EnsureSuccessStatusCode();
        Assert.Equal(role, (await response.Content.ReadFromJsonAsync<SalesOutletMemberDto>(Ct))?.Role);
    }

    private static async Task<SalesOutletProductDto> CreateProduct(HttpClient client, int outlet, decimal price, int? stock = null)
    {
        using var response = await client.PostAsJsonAsync($"{Url}/{outlet}/products",
            new { name = "Soda", price, stock, sku = " l001 " }, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SalesOutletProductDto>(Ct))!;
    }

    private async Task<(HttpClient Client, int Id)> Login(bool admin = false, bool legacyShopPrivilege = false, string? outletPrivilege = null)
    {
        var client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
        var user = new User
        {
            Username = $"outlet-{Guid.NewGuid():N}",
            PasswordHash = TestHelper.GetSeedPasswordHash("disposable-test-only"),
            IsActive = true,
        };
        var role = new Role { Name = admin ? "Admin" : user.Username };
        if (legacyShopPrivilege)
            role.RolePrivileges.Add(new() { Privilege = new() { Key = "shop_management", Name = "Shop management" } });
        if (outletPrivilege is not null)
            role.RolePrivileges.Add(new() { Privilege = new() { Key = outletPrivilege, Name = outletPrivilege } });
        user.UserRoles.Add(new() { Role = role });
        db.Users.Add(user);
        await db.SaveChangesAsync(Ct);
        var response = await scope.ServiceProvider.GetRequiredService<IAuthService>().LoginAsync(new(user.Username, "disposable-test-only"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response!.Token);
        return (client, user.Id);
    }

    private sealed class Clients(params HttpClient[] values) : IDisposable
    {
        public void Dispose()
        {
            foreach (var client in values) client.Dispose();
        }
    }
}
