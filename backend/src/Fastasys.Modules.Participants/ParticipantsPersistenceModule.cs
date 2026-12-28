using Fastasys.Modules.Participants.Persistence;
using Fastasys.ApiService.Modules.Participants.IdCards;
using Fastasys.ApiService.Modules.Participants.Photo;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Participants;

public static class ParticipantsPersistenceModule
{
    public static IServiceCollection AddParticipantsPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<ParticipantsDbContext>(ParticipantsDbContext.HistoryTable, "ParticipantsFallback")
            .AddScoped<IIdCardTemplateOperations, IdCardTemplateOperations>()
            .AddScoped<IParticipantPhotoOperations, ParticipantPhotoOperations>();
}
