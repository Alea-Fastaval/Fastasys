using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Tickets.Entitlements;
using Fastasys.ApiService.Modules.Tickets.Catalog;
using Fastasys.ApiService.Modules.Tickets.Categories;
using Fastasys.Modules.Tickets.Persistence;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Tickets;

public static class TicketsPersistenceModule
{
    public static IServiceCollection AddTicketsPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<TicketsDbContext>(TicketsDbContext.HistoryTable, "TicketsFallback")
            .AddScoped<ITicketCatalogOperations, TicketCatalogOperations>()
            .AddScoped<ITicketCategoryOperations, TicketCategoryOperations>()
            .AddScoped<ITicketAssignmentWrites, TicketAssignmentWrites>()
            .AddScoped<ITicketAssignmentEditor, TicketAssignmentEditor>();
}
