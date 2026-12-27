using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Wear.Contracts;

/// <summary>
/// The kinds of wear attributes (the previous system wear_attributes.attribute_type). The previous system let staff add other kinds, but it
/// only ever showed these four, in this order (Wear::getAttributeOrder); the list was fixed on 2026-11-26.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<WearAttributeKind>))]
public enum WearAttributeKind
{
    Model,
    Design,
    Color,
    Size,
}
