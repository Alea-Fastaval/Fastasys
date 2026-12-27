using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.ApiService.ReadProjections.Participants;
using Fastasys.ApiService.Workflows.Participants;

namespace Fastasys.ApiService.Modules.Participants;

internal static class ParticipantsModule
{
    public static IServiceCollection AddParticipantsModule(this IServiceCollection services) =>
        services.AddScoped<SaveParticipant>()
            .AddScoped<RecordArrival>()
            .AddScoped<IParticipantEligibility, ParticipantEligibility>()
            .AddScoped<IParticipantLodgingFacts, ParticipantEligibility>()
            .AddScoped<DeleteParticipant>()
            .AddScoped<IArrivalFacts, ArrivalFacts>();
}
