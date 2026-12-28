using Fastasys.Modules.Tickets;
using Fastasys.ApiService.Modules.Tickets.Catalog;
using Fastasys.ApiService.Modules.Tickets.Contracts;

namespace Fastasys.ApiService.Modules.Tickets;

internal static class TicketsModule
{
    public static IServiceCollection AddTicketsModule(this IServiceCollection services) => services
        .AddTicketsPersistence()
        .AddScoped<ITicketCatalog, TicketCatalog>()
        .AddScoped<IParticipantTicketFacts, TicketCatalog>()
        .AddScoped<ITicketLodgingFacts, TicketCatalog>();
}
