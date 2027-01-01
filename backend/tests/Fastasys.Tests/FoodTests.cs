using FoodDbContext = Fastasys.Modules.Food.Persistence.FoodDbContext;
using System.Net.Http.Json;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Food.Catalog;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Food.Distribution;
using Fastasys.ApiService.Modules.Food.Orders;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Services;
using Fastasys.Tests.testHelpers;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;


namespace Fastasys.Tests;

public class FoodTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [PostgresFact]
    public async Task StaffCanCreateServingsAndTransferAnUndeliveredPortion()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var factory = new PostgresWebApplicationFactory(database.ConnectionString);
        var seller = new Participant { FirstName = "Food seller" };
        var buyer = new Participant { FirstName = "Food buyer" };
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.Participants.AddRange(seller, buyer);
            await db.SaveChangesAsync(Ct);
        }

        var helper = new TestHelper(factory);
        using var unprivileged = await helper.CreateClientWithPrivilegeAsync([]);
        using var staff = await helper.CreateClientWithPrivilegeAsync(
            ["food_edit", "food_participant_edit", "food_distribute_edit", "food_marketplace_edit"]);
        var date = new DateOnly(2037, 3, 26);
        var servingFields = new FoodServingRequest(date, MealPeriod.Lunch, new(12, 0), new(14, 0));
        var lunch = await CreateServing(staff, servingFields);
        Assert.Empty(lunch.FoodTypeIds);
        var nextDay = await CreateServing(staff, servingFields with { Date = date.AddDays(1) });
        var dinner = await CreateServing(staff, servingFields with { MealPeriod = MealPeriod.Dinner, StartsAt = new(17, 0), EndsAt = new(19, 0) });
        var fields = new FoodTypeRequest("Kyllingesandwich", "Chicken sandwich", 49.50m, MealPeriod.Dinner, FoodDiet.Standard, [dinner.Id],
            " Dagens ret ", "Daily dish", false);
        using var anonymous = factory.CreateClient();
        using var unauthorizedCatalog = await anonymous.GetAsync("/api/food/types", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedCatalog.StatusCode);
        using var forbiddenCatalog = await unprivileged.GetAsync("/api/food/types", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenCatalog.StatusCode);
        using var rejected = await unprivileged.PostAsJsonAsync("/api/food/types", fields, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);

        using var dishResponse = await staff.PostAsJsonAsync("/api/food/types", fields, Ct);
        Assert.Equal(HttpStatusCode.Created, dishResponse.StatusCode);
        var dish = (await dishResponse.Content.ReadFromJsonAsync<FoodType>(Ct))!;
        Assert.False(dish.IsOfferedInSignup);
        Assert.Equal("Dagens ret", dish.DescriptionDanish);
        Assert.Equal("Daily dish", dish.DescriptionEnglish);
        var lunchDish = fields with { MealPeriod = MealPeriod.Lunch, ServingIds = [lunch.Id] };
        var multiDayDish = lunchDish with { ServingIds = [lunch.Id, nextDay.Id] };
        using var rejectedCreate = await staff.PostAsJsonAsync("/api/food/types", multiDayDish, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedCreate.StatusCode);
        using var rejectedEdit = await staff.PutAsJsonAsync($"/api/food/types/{dish.Id}", multiDayDish, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedEdit.StatusCode);
        using var updated = await staff.PutAsJsonAsync($"/api/food/types/{dish.Id}", lunchDish, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var servings = await staff.GetFromJsonAsync<FoodServingDto[]>("/api/food/servings", Ct);
        Assert.Equal(dish.Id, Assert.Single(servings!.Single(s => s.Id == lunch.Id).FoodTypeIds));
        Assert.Empty(servings!.Single(s => s.Id == dinner.Id).FoodTypeIds);
        var root = $"/api/food/servings/{lunch.Id}";
        var newTimes = new ServingTimesRequest(new(12, 30), new(14, 30));
        using var deniedEdit = await unprivileged.PutAsJsonAsync(root, newTimes, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedEdit.StatusCode);
        using var deniedDelete = await unprivileged.DeleteAsync(root, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedDelete.StatusCode);
        using var invalidEdit = await staff.PutAsJsonAsync(root, newTimes with { EndsAt = newTimes.StartsAt }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalidEdit.StatusCode);
        using var edit = await staff.PutAsJsonAsync(root, newTimes, Ct);
        edit.EnsureSuccessStatusCode();
        var edited = (await edit.Content.ReadFromJsonAsync<FoodServingDto>(Ct))!;
        Assert.Equal(newTimes.StartsAt, edited.StartsAt);
        Assert.Equal(newTimes.EndsAt, edited.EndsAt);
        Assert.Equal(dish.Id, Assert.Single(edited.FoodTypeIds));
        using var assignedDelete = await staff.DeleteAsync(root, Ct);
        Assert.Equal(HttpStatusCode.Conflict, assignedDelete.StatusCode);

        using var removableResponse = await staff.PostAsJsonAsync("/api/food/types", fields, Ct);
        Assert.Equal(HttpStatusCode.Created, removableResponse.StatusCode);
        var removable = (await removableResponse.Content.ReadFromJsonAsync<FoodType>(Ct))!;
        var removableUrl = $"/api/food/types/{removable.Id}";
        using var deniedTypeDelete = await unprivileged.DeleteAsync(removableUrl, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedTypeDelete.StatusCode);
        using var typeDelete = await staff.DeleteAsync(removableUrl, Ct);
        Assert.Equal(HttpStatusCode.NoContent, typeDelete.StatusCode);
        using var retriedTypeDelete = await staff.DeleteAsync(removableUrl, Ct);
        Assert.Equal(HttpStatusCode.NoContent, retriedTypeDelete.StatusCode);
        var types = await staff.GetFromJsonAsync<FoodType[]>("/api/food/types", Ct);
        Assert.DoesNotContain(types!, type => type.Id == removable.Id);

        using var emptyDelete = await staff.DeleteAsync($"/api/food/servings/{dinner.Id}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, emptyDelete.StatusCode);
        Assert.DoesNotContain((await staff.GetFromJsonAsync<FoodServingDto[]>("/api/food/servings", Ct))!, s => s.Id == dinner.Id);
        using var order = await staff.PutAsJsonAsync(root + "/order", new SetFoodOrderDto(seller.Id, dish.Id, 2), Ct);
        Assert.Equal(HttpStatusCode.NoContent, order.StatusCode);
        using var orderedTypeDelete = await staff.DeleteAsync($"/api/food/types/{dish.Id}", Ct);
        Assert.Equal(HttpStatusCode.Conflict, orderedTypeDelete.StatusCode);
        using var dateChange = await staff.PutAsJsonAsync($"/api/food/types/{dish.Id}", lunchDish with { ServingIds = [nextDay.Id] }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, dateChange.StatusCode);
        var lookup = root + $"/participants/{ParticipantBadge.Ean8ForParticipant(seller.Id, date.Year)}";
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
        var overview = await staff.GetFromJsonAsync<DatedFoodCount[]>("/api/food/servings/counts", Ct);
        Assert.Equal(1, Assert.Single(overview!, c => c.FoodTypeId == dish.Id).HandedOut);

        using var undone = await staff.PutAsync(root + $"/handouts/{handout.RequestId}/undo", null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, undone.StatusCode);
        overview = await staff.GetFromJsonAsync<DatedFoodCount[]>("/api/food/servings/counts", Ct);
        var afterUndo = Assert.Single(overview!, c => c.FoodTypeId == dish.Id);
        Assert.Equal(2, afterUndo.Ordered);
        Assert.Equal(0, afterUndo.HandedOut);
        sellerOrders = await staff.GetFromJsonAsync<FoodParticipantDto>(lookup, Ct);
        Assert.Equal(1, Assert.Single(sellerOrders!.Orders).Remaining);
    }

    [PostgresFact]
    public async Task ConcurrentHandoutsCannotExceedTheOrderedQuantity()
    {
        await using var database = await PostgresTestDatabase.CreateMigratedAsync(Ct);
        await using var db = new FastasysDbContext(database.Options);
        var person = new Participant { FirstName = "Last breakfast" };
        var dish = new FoodType { Name = "Morgenmad", NameEnglish = "Breakfast", MealPeriod = MealPeriod.Breakfast, Diet = FoodDiet.Standard };
        db.AddRange(person, dish);
        await db.SaveChangesAsync(Ct);
        await using var foodDb = new FoodDbContext(database.FoodOptions);
        var catalog = new FoodController(new FoodAdministration(foodDb), new ServingOrderOperations(foodDb));
        var fields = new FoodServingRequest(new DateOnly(2037, 3, 26), MealPeriod.Breakfast, new(8, 0), new(10, 0));
        var created = Assert.IsType<ObjectResult>((await catalog.CreateServing(fields, Ct)).Result);
        var serving = Assert.IsType<FoodServingDto>(created.Value);
        var assigned = await catalog.UpdateType(dish.Id, new(dish.Name, dish.NameEnglish, 45, MealPeriod.Breakfast, FoodDiet.Standard, [serving.Id]), Ct);
        Assert.NotNull(assigned.Value);
        Assert.IsType<NoContentResult>(await catalog.SetOrder(serving.Id, new(person.Id, dish.Id, 1), Ct));

        async Task<IActionResult> HandOut()
        {
            await using var worker = new FastasysDbContext(database.Options);
            await using var workerFood = new FoodDbContext(database.FoodOptions);
            return await new FoodOperationsController(worker, new PortionOperations(workerFood), ParticipantModuleTestServices.Resolve<IParticipantEligibility>(worker)).HandOut(serving.Id, new(Guid.NewGuid(), person.Id, dish.Id), Ct);
        }

        var results = await Task.WhenAll(HandOut(), HandOut());
        Assert.Single(results.OfType<OkObjectResult>());
        Assert.Single(results.OfType<ConflictObjectResult>());
        Assert.Equal(1, await db.FoodHandouts.CountAsync(Ct));
        var count = Assert.Single(await catalog.GetAllCounts(Ct), c => c.FoodTypeId == dish.Id);
        Assert.Equal(1, count.Ordered);
        Assert.Equal(1, count.HandedOut);
    }

    private static async Task<FoodServingDto> CreateServing(HttpClient staff, FoodServingRequest request)
    {
        using var response = await staff.PostAsJsonAsync("/api/food/servings", request, Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<FoodServingDto>(Ct))!;
    }
}
