using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.Modules.Participants.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Participants;

public static class ParticipantsDemoSeed
{
    public static async Task SeedDemoParticipantsAsync(this IServiceProvider services)
    {
        var db = services.GetRequiredService<ParticipantsDbContext>();
        var p1 = new Participant
        {
            FirstName = "Mads",
            LastName = "Hansen",
            Email = "mads@example.invalid",
            PhoneNumber = "12345678",
            BirthDate = new DateOnly(1995, 5, 12),
            AddressLine1 = "Vestergade 12",
            ZipCode = "8000",
            City = "Aarhus",
            CheckedInAt = DateTime.UtcNow.AddHours(-2)
        };

        var p2 = new Participant
        {
            FirstName = "Sofie",
            LastName = "Nielsen",
            Email = "sofie@example.invalid",
            PhoneNumber = "87654321",
            BirthDate = new DateOnly(1998, 9, 24),
            AddressLine1 = "Nørrebrogade 45",
            ZipCode = "2200",
            City = "København N",
            CategoryId = ParticipantCategoryIds.Organizer
        };

        db.Participants.AddRange(p1, p2);

        await db.SaveChangesAsync();
    }
}
