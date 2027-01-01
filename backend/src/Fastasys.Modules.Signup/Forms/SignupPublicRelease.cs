using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fastasys.ApiService.Modules.Signup.Forms;

/// <summary>A release belongs to one calendar revision and one festival edition; missing/invalid data never approves it.</summary>
public sealed record SignupPublicRelease(int Revision, bool Enabled = false, int? DatesRevision = null, int? Year = null)
{
    public const string Key = "public-release";

    public bool AppliesTo(int datesRevision, int? year) =>
        Enabled && year.HasValue && Year == year && DatesRevision == datesRevision;

    public static SignupPublicRelease Read(int revision, string? definition)
    {
        try
        {
            var json = definition is null ? null : JsonNode.Parse(definition) as JsonObject;
            return json is not null
                && json["enabled"] is JsonValue state && state.TryGetValue<bool>(out var enabled)
                && json["datesRevision"] is JsonValue dates && dates.TryGetValue<int>(out var datesRevision)
                && json["year"] is JsonValue edition && edition.TryGetValue<int>(out var year)
                ? new(revision, enabled, datesRevision, year)
                : new(revision);
        }
        catch (JsonException)
        {
            return new(revision);
        }
    }

    public string Definition() => SignupFormJson.Serialize(new JsonObject
    {
        ["enabled"] = Enabled,
        ["datesRevision"] = DatesRevision,
        ["year"] = Year,
    });
}
