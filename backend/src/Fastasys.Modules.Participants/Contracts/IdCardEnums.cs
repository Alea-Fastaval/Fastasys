using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Data.Entities;

/// <summary>the previous system idtemplates_items.itemtype: photo, text, barcode.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IdCardItemType>))]
public enum IdCardItemType
{
    Photo,
    Text,
    Barcode
}

/// <summary>
/// What a text item on an ID card shows. The previous system idtemplates_items.datasource had id, name, doctorname, workarea,
/// scenario and group. Agreed 2026-11-21: doctorname ("Dr. + Navn"), scenario (the participant's own game) and group
/// (the ungdomsskole) are dropped, and the pronouns are added (the previous system only had them on its separate badge generator).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<IdCardDataSource>))]
public enum IdCardDataSource
{
    // "ID": the participant number
    Id,
    // "Navn": the chosen name (Participant.DisplayName)
    Name,
    // "Arbejdsområde": the organizer area, e.g. "Kiosken"
    OrganizerArea,
    // "Pronomen": e.g. "Hun/Hende" in the participant's language; blank when they gave none
    Pronouns
}
