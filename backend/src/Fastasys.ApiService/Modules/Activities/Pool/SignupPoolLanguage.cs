using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Modules.Activities.Pool;

public static class SignupPoolLanguage
{
    // The flag: the previous system shows dk or uk only when the participant's activity languages are exactly Danish or exactly
    // English (deltagere.sprog 'dansk' or 'engelsk'); any other set gets none
    public static string? LanguageFlag(IReadOnlyCollection<ParticipantLanguage> languages) =>
        languages.Count != 1 ? null : languages.Single() switch
        {
            ParticipantLanguage.Danish => "dk",
            ParticipantLanguage.English => "uk",
            _ => null
        };

}
