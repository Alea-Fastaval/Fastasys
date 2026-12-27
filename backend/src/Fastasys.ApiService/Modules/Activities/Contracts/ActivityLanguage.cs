using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

/// <summary>the previous system aktiviteter.sprog (dansk, engelsk, dansk+engelsk) and lang_gm (da, en, both).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActivityLanguage>))]
public enum ActivityLanguage
{
    Danish,
    English,
    DanishAndEnglish
}
