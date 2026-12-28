using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.Modules.Activities.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Fastasys.Modules.Activities;

public static class ActivitiesDemoSeed
{
    public static async Task SeedDemoActivitiesAsync(this IServiceProvider services)
    {
        var db = services.GetRequiredService<ActivitiesDbContext>();
        // Demo Activities
        var act1 = new Activity
        {
            Title = "Skygger over Fastaval",
            TitleEnglish = "Shadows Over Fastaval",
            DescriptionDanish = "Et stemningsfuldt rædselsscenarie i 1920'ernes Arkham.",
            DescriptionEnglish = "An immersive horror scenario set in 1920s Arkham.",
            Author = "Lars Jensen",
            Type = ActivityType.Scenario,
            DurationHours = 4,
            MinPlayersPerTeam = 3,
            MaxPlayersPerTeam = 5,
            GameMastersPerTeam = 1,
            Price = 30,
            MinAge = 15,
            KarmaType = KarmaType.Big,
            PlayerLanguage = ActivityLanguage.Danish,
            GameMasterLanguage = ActivityLanguage.DanishAndEnglish
        };

        var act2 = new Activity
        {
            Title = "Fastaval Brætspilsmesterskab",
            TitleEnglish = "Fastaval Board Game Championship",
            DescriptionDanish = "Turnering i klassiske strategispil.",
            DescriptionEnglish = "Competitive board gaming tournament featuring strategy classics.",
            Author = "Fastaval Board Game Team",
            Type = ActivityType.BoardGame,
            DurationHours = 3,
            MinPlayersPerTeam = 4,
            MaxPlayersPerTeam = 16,
            GameMastersPerTeam = 1,
            Price = 20,
            MaxSignups = 64,
            IsReplayable = true,
            KarmaType = KarmaType.Small,
            PlayerLanguage = ActivityLanguage.DanishAndEnglish,
            GameMasterLanguage = ActivityLanguage.DanishAndEnglish
        };

        db.Activities.AddRange(act1, act2);

        await db.SaveChangesAsync();
    }
}
