using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.Tests;

public class FoodTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StaffCanCreateServingsAndTransferAnUndeliveredPortion()
    {
        var seller = new Participant { FirstName = "Food seller" };
        var buyer = new Participant { FirstName = "Food buyer" };
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InfosysDbContext>();
            db.Participants.AddRange(seller, buyer);
            await db.SaveChangesAsync(Ct);
        }

        var helper = new TestHelper(factory);
        using var unprivileged = await helper.CreateClientWithPrivilegeAsync([]);
        using var staff = await helper.CreateClientWithPrivilegeAsync(
            ["food_edit", "food_participant_edit", "food_distribute_edit", "food_marketplace_edit"]);
        var fields = new FoodTypeRequest("Kyllingesandwich", "Chicken sandwich", 49.50m, MealPeriod.Lunch, FoodDiet.Standard);
        using var rejected = await unprivileged.PostAsJsonAsync("/api/food/types", fields, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);

        using var dishResponse = await staff.PostAsJsonAsync("/api/food/types", fields, Ct);
        Assert.Equal(HttpStatusCode.Created, dishResponse.StatusCode);
        var dish = (await dishResponse.Content.ReadFromJsonAsync<FoodType>(Ct))!;
        var date = new DateOnly(2037, 3, 26);
        var servingFields = new FoodServingRequest(date, MealPeriod.Lunch, new(12, 0), new(14, 0), [dish.Id]);
        var lunch = await CreateServing(staff, servingFields);
        var nextDay = await CreateServing(staff, servingFields with { Date = date.AddDays(1) });
        var root = $"/api/food/servings/{lunch.Id}";
        using var order = await staff.PutAsJsonAsync(root + "/order", new SetFoodOrderDto(seller.Id, dish.Id, 2), Ct);
        Assert.Equal(HttpStatusCode.NoContent, order.StatusCode);
        var lookup = root + $"/participants/{ParticipantRules.Ean8ForParticipant(seller.Id, date.Year)}";
        var sellerOrders = await staff.GetFromJsonAsync<FoodParticipantDto>(lookup, Ct);
        Assert.Equal(2, Assert.Single(sellerOrders!.Orders).Remaining);
        var tomorrow = await staff.GetFromJsonAsync<FoodParticipantDto>($"/api/food/servings/{nextDay.Id}/participants/{seller.Id}", Ct);
        Assert.Empty(tomorrow!.Orders);

        var handout = new FoodPortionRequest(Guid.NewGuid(), seller.Id, dish.Id);
        using var handedOut = await staff.PostAsJsonAsync(root + "/handouts", handout, Ct);
        using var duplicate = await staff.PostAsJsonAsync(root + "/handouts", handout, Ct);
        Assert.Equal(HttpStatusCode.OK, handedOut.StatusCode);
        Assert.Equal(HttpStatusCode.OK, duplicate.StatusCode);

        var offer = handout with { RequestId = Guid.NewGuid() };
        using var offered = await staff.PostAsJsonAsync(root + "/offers", offer, Ct);
        Assert.Equal(HttpStatusCode.NoContent, offered.StatusCode);
        using var unavailable = await staff.PostAsJsonAsync(root + "/handouts", handout with { RequestId = Guid.NewGuid() }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
        using var transferred = await staff.PutAsJsonAsync(root + $"/offers/{offer.RequestId}/transfer", new FoodTransferRequest(buyer.Id), Ct);
        Assert.Equal(HttpStatusCode.NoContent, transferred.StatusCode);
        using var retried = await staff.PutAsJsonAsync(root + $"/offers/{offer.RequestId}/transfer", new FoodTransferRequest(buyer.Id), Ct);
        Assert.Equal(HttpStatusCode.NoContent, retried.StatusCode);

        var buyerOrders = await staff.GetFromJsonAsync<FoodParticipantDto>(root + $"/participants/{buyer.Id}", Ct);
        Assert.Equal(1, Assert.Single(buyerOrders!.Orders).Remaining);
        var counts = await staff.GetFromJsonAsync<FoodServingCount[]>(root + "/counts", Ct);
        Assert.Equal(new FoodServingCount(dish.Id, Ordered: 2, HandedOut: 1), Assert.Single(counts!));

        using var undone = await staff.PutAsync(root + $"/handouts/{handout.RequestId}/undo", null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, undone.StatusCode);
        sellerOrders = await staff.GetFromJsonAsync<FoodParticipantDto>(lookup, Ct);
        Assert.Equal(1, Assert.Single(sellerOrders!.Orders).Remaining);
    }

    [PostgresFact]
    public async Task ConcurrentHandoutsCannotExceedTheOrderedQuantity()
    {
        await using var database = await PostgresTestDatabase.CreateAsync(Ct);
        await using var db = new InfosysDbContext(database.Options);
        await db.Database.MigrateAsync(Ct);
        var person = new Participant { FirstName = "Last breakfast" };
        var dish = new FoodType { Name = "Morgenmad", NameEnglish = "Breakfast", MealPeriod = MealPeriod.Breakfast, Diet = FoodDiet.Standard };
        db.AddRange(person, dish);
        await db.SaveChangesAsync(Ct);
        var catalog = new FoodController(db);
        var fields = new FoodServingRequest(new DateOnly(2037, 3, 26), MealPeriod.Breakfast, new(8, 0), new(10, 0), [dish.Id]);
        var created = Assert.IsType<ObjectResult>((await catalog.CreateServing(fields, Ct)).Result);
        var serving = Assert.IsType<FoodServingDto>(created.Value);
        Assert.IsType<NoContentResult>(await catalog.SetOrder(serving.Id, new(person.Id, dish.Id, 1), Ct));

        async Task<IActionResult> HandOut()
        {
            await using var worker = new InfosysDbContext(database.Options);
            return await new FoodOperationsController(worker).HandOut(serving.Id, new(Guid.NewGuid(), person.Id, dish.Id), Ct);
        }

        var results = await Task.WhenAll(HandOut(), HandOut());
        Assert.Single(results.OfType<OkObjectResult>());
        Assert.Single(results.OfType<ConflictObjectResult>());
        Assert.Equal(1, await db.FoodHandouts.CountAsync(Ct));
    }

    private static async Task<FoodServingDto> CreateServing(HttpClient staff, FoodServingRequest request)
    {
        using var response = await staff.PostAsJsonAsync("/api/food/servings", request, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<FoodServingDto>(Ct))!;
    }
}
