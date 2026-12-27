using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.HeroForce.Contracts;

/// <summary>
/// The parts of a day a participant can say they can help the hero force (the previous system: the hours of
/// deltagere_gdstilmeldinger.period): 7-12, 12-17 and 17-24 in Danish time.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<HeroPeriod>))]
public enum HeroPeriod
{
    // "7-12", Morgen
    Morning,

    // "12-17", Eftermiddag
    Afternoon,

    // "17-24", Aften
    Evening,
}
