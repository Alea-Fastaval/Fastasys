using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>the previous system deltagere.main_lang: da, en.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PreferredLanguage>))]
public enum PreferredLanguage
{
    Danish,
    English
}

/// <summary>the previous system deltagere.sprog: dansk, engelsk, skandinavisk.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ParticipantLanguage>))]
public enum ParticipantLanguage
{
    Danish,
    English,
    Scandinavian
}
