using Fastasys.ApiService.Modules.Communications.Contracts;
using Fastasys.ApiService.Modules.Communications.Notifications;
using Fastasys.ApiService.Modules.Communications.Templates;
using Fastasys.Modules.Communications.Contracts;
using Fastasys.Modules.Communications.History;
using Fastasys.Modules.Communications.Feedback;
using Fastasys.Modules.Communications.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Communications;

public static class CommunicationsModule
{
    public static IServiceCollection AddCommunicationsModule(this IServiceCollection services) =>
        services.AddModuleDbContext<CommunicationsDbContext>(CommunicationsDbContext.HistoryTable, "CommunicationsFallback")
            .AddSingleton<IEmailTemplateAvailability, EmailTemplateAvailability>()
            .AddSingleton<IMockNotificationService, MockNotificationService>()
            .AddScoped<IEmailTemplateEditor, EmailTemplateEditor>()
            .AddSingleton<IImmediateMailTransport, SmtpMailTransport>()
            .AddScoped<ITemplateMailSender, TemplateMailSender>()
            .AddScoped<IStaffFeedbackSender, StaffFeedbackSender>()
            .AddScoped<ICommunicationsHistory, CommunicationsHistory>();

    public static async Task SeedDemoCommunicationsAsync(this IServiceProvider services, int adminUserId)
    {
        var db = services.GetRequiredService<CommunicationsDbContext>();
        db.Newsletters.Add(new Newsletter
        {
            Subject = "Velkommen til Fastaval 2026!",
            Body = "Information om program, spilafvikling og Hero Force / Heltestyrken vagter.",
            CreatedAt = DateTime.UtcNow.AddDays(-5),
            SentAt = DateTime.UtcNow.AddDays(-5),
            RecipientCount = 2
        });

        db.Tickets.Add(new Ticket
        {
            Title = "Glemt kodeord til tilmelding",
            Description = "Kan ikke nulstille min adgangskode via email.",
            Status = TicketStatus.Open,
            CreatedById = adminUserId,
            CreatedAt = DateTime.UtcNow.AddHours(-6)
        });

        await db.SaveChangesAsync();
    }
}
