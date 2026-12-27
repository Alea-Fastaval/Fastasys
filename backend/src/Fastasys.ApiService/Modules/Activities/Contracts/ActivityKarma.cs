using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Activities.Contracts;

/// <summary>the previous system aktiviteter.karmatype. The numeric values are the legacy ones used by the karma calculation.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<KarmaType>))]
public enum KarmaType
{
    None = 0,
    Big = 1,
    Medium = 2,
    Small = 3
}

/// <summary>the previous system aktiviteter.auto_signup_category.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AutoSignupCategory>))]
public enum AutoSignupCategory
{
    None,
    All,
    Organizer,
    Author,
    Designer
}
