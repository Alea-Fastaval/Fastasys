using Fastasys.Modules.Boardgames.Contracts;
using Fastasys.Modules.Boardgames.Loans;
using Fastasys.Modules.Boardgames.Persistence;
using Fastasys.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Boardgames;

public static class BoardgamesModule
{
    public static IServiceCollection AddBoardgamesModule(this IServiceCollection services) =>
        services.AddModuleDbContext<BoardgamesDbContext>(BoardgamesDbContext.HistoryTable, "BoardgamesFallback")
            .AddScoped<IBoardgames, BoardgameOperations>();

    public static Task MigrateBoardgamesAsync(this IServiceProvider services, CancellationToken ct = default) =>
        services.GetRequiredService<BoardgamesDbContext>().Database.MigrateAsync(ct);

    // Called only by the existing development-demo seed path.
    public static async Task SeedDemoBoardgamesAsync(this IServiceProvider services)
    {
        var db = services.GetRequiredService<BoardgamesDbContext>();
        db.Boardgames.AddRange(
            new Boardgame { Title = "Catan", Author = "Klaus Teuber", Publisher = "Kosmos", MinPlayers = 3, MaxPlayers = 4, PlayingTimeMinutes = 90, Barcode = "BG001", IsPresent = true },
            new Boardgame { Title = "Ticket to Ride", Author = "Alan R. Moon", Publisher = "Days of Wonder", MinPlayers = 2, MaxPlayers = 5, PlayingTimeMinutes = 60, Barcode = "BG002", IsPresent = true },
            new Boardgame { Title = "Codenames", Author = "Vlaada Chvátil", Publisher = "CGE", MinPlayers = 2, MaxPlayers = 8, PlayingTimeMinutes = 15, Barcode = "BG003", IsPresent = true }
        );
        await db.SaveChangesAsync();
    }
}
