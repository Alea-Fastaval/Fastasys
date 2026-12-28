using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.Modules.Participants;
using Fastasys.Modules.Boardgames.Contracts;
using Fastasys.ApiService.Modules.Participants.CheckIn.LiveUpdates;
using Microsoft.AspNetCore.Http.Connections;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.ReadProjections.Participants;
using Fastasys.ApiService.Workflows.Participants;

namespace Fastasys.ApiService.Modules.Participants;

internal static class ParticipantsModule
{
    public static IServiceCollection AddParticipantsModule(this IServiceCollection services)
    {
        services.AddSignalR();
        return services.AddParticipantsPersistence().AddScoped<SaveParticipant>()
            .AddScoped<RecordArrival>()
            .AddScoped<ICheckInChangePublisher, CheckInLivePublisher>()
            .AddScoped<IParticipantEligibility, ParticipantEligibility>()
            .AddScoped<IBoardgameBorrowers, ParticipantEligibility>()
            .AddScoped<IParticipantLodgingFacts, ParticipantEligibility>()
            .AddScoped<IParticipantSignupWrites, ParticipantSignupWrites>()
            .AddScoped<DeleteParticipant>()
            .AddScoped<IArrivalFacts, ArrivalFacts>();
    }

    public static IEndpointRouteBuilder MapCheckInLiveUpdates(this IEndpointRouteBuilder endpoints)
    {
        // Initially use header-authenticated long polling. Browser WebSockets/SSE put bearer tokens in
        // the URL; enable those only after end-to-end reverse proxy and logging configuration is verified.
        endpoints.MapHub<CheckInLiveHub>("/api/live/check-ins", options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.LongPolling.PollTimeout = TimeSpan.FromSeconds(25);
            options.CloseOnAuthenticationExpiration = true;
        });
        return endpoints;
    }
}
