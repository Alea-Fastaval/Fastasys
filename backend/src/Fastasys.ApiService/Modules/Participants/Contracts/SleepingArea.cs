using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Participants.Contracts;

/// <summary>the previous system deltagere.sleeping_area: regular, sober, youth, organizer, family.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SleepingArea>))]
public enum SleepingArea
{
    Regular,
    Sober,
    Youth,
    Organizer,
    Family
}

public static class SleepingAreaValues
{
    // The previous system deltagere.sleeping_area values (sleeping_area:<value>)
    public static IReadOnlyDictionary<string, SleepingArea> Options { get; } = new ReadOnlyDictionary<string, SleepingArea>(new Dictionary<
        string,
        SleepingArea
    >(StringComparer.Ordinal)
    {
        ["regular"] = SleepingArea.Regular,
        ["sober"] = SleepingArea.Sober,
        ["youth"] = SleepingArea.Youth,
        ["organizer"] = SleepingArea.Organizer,
        ["family"] = SleepingArea.Family,
    });

    public static bool TryRead(string key, out SleepingArea area) => Options.TryGetValue(key, out area);
    public static string KeyOf(SleepingArea area) => Options.Single(entry => entry.Value == area).Key;
}
