using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Tickets.Catalog;
using Fastasys.ApiService.Modules.Tickets.Categories;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fastasys.Tests;

public class TicketCategoriesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TicketTypesController Types(TicketCatalogTestDatabase database) =>
        new(database.Api, Options.Create(new ConventionOptions { Start = new DateOnly(2027, 3, 24), End = new DateOnly(2027, 3, 28) }),
            NullLogger<TicketTypesController>.Instance, new TicketCatalogOperations(database.Catalog));

    [PostgresFact]
    public async Task CategoryInUseWithoutSalesCannotBeDeletedAndArchivingPreservesTicketAndAllowsEdits()
    {
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        var categories = new TicketCategoriesController(new TicketCategoryOperations(database.Catalog));
        var created = await categories.Create(new("  Gæstekort  ", "Guest pass"), Ct);
        var category = Assert.IsType<TicketCategoryDto>(Assert.IsType<ObjectResult>(created.Result).Value);
        Assert.Equal("Gæstekort", category.NameDa);

        var types = Types(database);
        var dto = new CreateTicketTypeDto
        {
            Name = "Manuelt",
            Price = 50,
            Kind = TicketKind.Other,
            TicketCategoryId = category.Id,
            IsAllConvention = true,
            IsOfferedInSignup = true,
        };
        var createdType = await types.Create(dto);
        var ticket = Assert.IsType<TicketTypeDto>(Assert.IsType<CreatedAtActionResult>(createdType.Result).Value);
        Assert.False(ticket.IsOfferedInSignup);
        Assert.Equal(0, ticket.SoldCount);
        Assert.Equal(category.Id, ticket.TicketCategoryId);

        var list = await categories.GetAll(Ct);
        Assert.Equal(1, Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<TicketCategoryDto>>(
            Assert.IsType<OkObjectResult>(list.Result).Value
        )).TicketCount);
        Assert.IsType<ConflictObjectResult>(await categories.Delete(category.Id, Ct));
        var archived = await categories.Archive(category.Id, Ct);
        Assert.True(Assert.IsType<TicketCategoryDto>(Assert.IsType<OkObjectResult>(archived.Result).Value).IsArchived);
        Assert.IsType<ConflictObjectResult>((await types.Create(dto)).Result);

        var update = new UpdateTicketTypeDto
        {
            Name = "Stadig tilknyttet",
            Price = 60,
            Kind = TicketKind.Other,
            IsAllConvention = true,
        };
        var updated = await types.Update(ticket.Id, update);
        Assert.Equal(category.Id, Assert.IsType<TicketTypeDto>(Assert.IsType<OkObjectResult>(updated.Result).Value).TicketCategoryId);
        Assert.IsType<OkObjectResult>((await types.Update(ticket.Id, update with { TicketCategoryId = null })).Result);
        Assert.IsType<NoContentResult>(await categories.Delete(category.Id, Ct));
    }

    [PostgresFact]
    public async Task CustomCategoryHasEditableLabelsButCannotAcquireASystemKind()
    {
        await using var database = await TicketCatalogTestDatabase.CreateAsync(Ct);
        var db = database.Api;
        var categories = new TicketCategoriesController(new TicketCategoryOperations(database.Catalog));
        Assert.IsType<BadRequestObjectResult>((await categories.Create(new("", "Guest"), Ct)).Result);
        var created = await categories.Create(new("Sponsor", "Sponsor"), Ct);
        var id = Assert.IsType<TicketCategoryDto>(Assert.IsType<ObjectResult>(created.Result).Value).Id;
        var updated = await categories.Update(id, new("Hjælper", "Helper"), Ct);
        var result = Assert.IsType<TicketCategoryDto>(Assert.IsType<OkObjectResult>(updated.Result).Value);
        Assert.Equal("Hjælper", result.NameDa);
        Assert.Equal("Helper", result.NameEn);

        var denied = await Types(database).Create(new CreateTicketTypeDto
        {
            Name = "Test",
            Price = 50,
            Kind = TicketKind.Entrance,
            TicketCategoryId = id,
            IsAllConvention = true,
        });
        Assert.IsType<BadRequestObjectResult>(denied.Result);
        Assert.Empty(db.TicketTypes);
    }
}
