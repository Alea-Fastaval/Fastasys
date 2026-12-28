using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Fastasys.ApiService.Modules.Signup.Forms;

// The signup form in the previous system's JSON shape (include/signup/pages/*.json), as the editor and the signup use it. The
// fields the editor edits directly are typed; everything else (display_logic, required_if, excludes, range …) is kept
// as it is in Advanced, which the editor shows as JSON and SignupFormRules checks.

// A text in both languages: {"en": …, "da": …}
public sealed record SignupTexts
{
    [JsonPropertyName("en")]
    public string? English { get; init; }

    [JsonPropertyName("da")]
    public string? Danish { get; init; }
}

public sealed record SignupPageDefinition
{
    // The page's address in the signup, per language
    [JsonPropertyName("slug")]
    public SignupTexts? Slug { get; init; }

    [JsonPropertyName("title")]
    public SignupTexts? Title { get; init; }

    // The pages are shown by this number
    [JsonPropertyName("order")]
    public int Order { get; init; }

    [JsonPropertyName("sections")]
    public IReadOnlyList<SignupSectionDefinition>? Sections { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Advanced { get; init; }
}

public sealed record SignupSectionDefinition
{
    [JsonPropertyName("headline")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SignupTexts? Headline { get; init; }

    // A section the signup fills itself (activities, food, hero, pronouns, submit, wear); the previous system shows it as
    // "Module : <id>" instead of "Section : <n>"
    [JsonPropertyName("module")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Module { get; init; }

    [JsonPropertyName("items")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SignupItemDefinition>? Items { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Advanced { get; init; }
}

public sealed record SignupItemDefinition
{
    // paragraph, text_input, text_area, checkbox, date, telephone, email, radio, select, list or hidden
    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("text")]
    public SignupTexts? Text { get; init; }

    // The input's name, which the signup maps to the participant (e.g. "email", "entry:partout")
    public const string StoredFieldKeyProperty = "infosys_id";

    [JsonPropertyName(StoredFieldKeyProperty)]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FieldKey { get; init; }

    // "Påkrævet". The previous system's editor saved the text "true"; it is read as true and stored as true (agreed 2026-12-05).
    // Left out when false, as the previous system removed the key.
    [JsonPropertyName("required")]
    [JsonConverter(typeof(LegacyBooleanConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Required { get; init; }

    // "Deaktiveret", like Required
    [JsonPropertyName("disabled")]
    [JsonConverter(typeof(LegacyBooleanConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Disabled { get; init; }

    // The choices of a radio or select item
    [JsonPropertyName("options")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SignupOptionDefinition>? Options { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Advanced { get; init; }
}

public sealed record SignupOptionDefinition
{
    // A few the previous system files have numbers here (0); they are read as text, which is what the browser sends anyway
    [JsonPropertyName("value")]
    [JsonConverter(typeof(LegacyTextConverter))]
    public string? Value { get; init; }

    [JsonPropertyName("text")]
    public SignupTexts? Text { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Advanced { get; init; }
}

public static class SignupFormJson
{
    // How the documents are stored: without nulls, and with æ, ø and å as they are
    public static readonly JsonSerializerOptions Storage = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static SignupPageDefinition ParsePage(string json) =>
        JsonSerializer.Deserialize<SignupPageDefinition>(json, Storage)
        ?? throw new JsonException("A signup page can't be null");

    public static string Serialize(SignupPageDefinition page) => JsonSerializer.Serialize(page, Storage);

    public static JsonObject ParseConfig(string json) =>
        JsonNode.Parse(json) as JsonObject ?? throw new JsonException("A signup config module must be a JSON object");

    public static string Serialize(JsonObject config) => config.ToJsonString(Storage);
}

// true/false, or the previous system's "true"/"false" texts
public sealed class LegacyBooleanConverter : JsonConverter<bool>
{
    public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.True => true,
            JsonTokenType.False => false,
            JsonTokenType.String when reader.GetString() == "true" => true,
            JsonTokenType.String when reader.GetString() == "false" => false,
            _ => throw new JsonException("Expected true or false"),
        };

    public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
        writer.WriteBooleanValue(value);
}

// A text, or a number read as its text
public sealed class LegacyTextConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number => JsonDocument.ParseValue(ref reader).RootElement.GetRawText(),
            JsonTokenType.Null => null,
            _ => throw new JsonException("Expected a text"),
        };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
