using Fastasys.Modules.Participants.Persistence;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Participants.Profile;
using Microsoft.EntityFrameworkCore;
using Fastasys.ApiService.Modules.Participants.IdCards;
using Fastasys.ApiService.Modules.Participants.Photo;
using Fastasys.ApiService.Modules.Participants.Profile;
using Fastasys.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Participants;

public static class ParticipantsPersistenceModule
{
    public static IServiceCollection AddParticipantsPersistence(this IServiceCollection services) =>
        services.AddModuleDbContext<ParticipantsDbContext>(ParticipantsDbContext.HistoryTable, "ParticipantsFallback")
            .AddScoped<IIdCardTemplateOperations, IdCardTemplateOperations>()
            .AddScoped<IParticipantPhotoOperations, ParticipantPhotoOperations>()
            .AddScoped<IProfileStore, ProfileStore>()
            .AddScoped<SaveParticipant>()
            .AddScoped<IParticipantCoreWrites, ParticipantCoreWrites>()
            .AddScoped<IParticipantSignupWrites, ParticipantSignupWrites>()
            .AddScoped<IParticipantCodeRecovery, ParticipantCodeRecoveryOperations>()
            .AddScoped<IParticipantSignupAccess, ParticipantSignupAccessOperations>()
            .AddDbContext<ParticipantsDbContext>((provider, options) =>
            {
                if (provider.GetService<AmountPaidLogInterceptor>() is { } log) options.AddInterceptors(log);
            });
}
