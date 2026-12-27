using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.ApiService.Modules.Communications.Templates;

namespace Fastasys.ApiService.Modules.Communications;

internal static class CommunicationsModule
{
    internal static IServiceCollection AddCommunicationsModule(this IServiceCollection services) =>
        services.AddSingleton<IEmailTemplateAvailability, EmailTemplateAvailability>()
            .AddSingleton<IMockNotificationService, MockNotificationService>();
}
