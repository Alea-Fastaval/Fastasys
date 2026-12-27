using Fastasys.ApiService.Services;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Fastasys.ApiService.Modules.Signup.Forms;

/// <summary>
/// Checks the signup form's pages and config modules before they are stored. The previous system checked nothing: its editor wrote
/// whatever the browser sent into the files, and developers edited the files by hand. Since the form now lives in the
/// database and the editor can change every rule ("Avanceret", agreed 2026-12-05), the server checks that a page has
/// the shape the signup understands: the keys the previous system's renderer (js/signup/render.js) and the signup plugin
/// (fv-tilmelding scripts/logic.js) read, with values of the right kind. Texts themselves are free.
/// </summary>
public static class SignupFormRules
{
    // Every item type the signup renders (SignupRender.render_*)
    public static readonly string[] ItemTypes =
        ["paragraph", "text_input", "text_area", "checkbox", "date", "telephone", "email", "radio", "select", "list", "hidden"];

    // The types the previous system's editor can add ("Tilføj Tekstelement" … "Tilføj liste"); select and hidden came from the files
    public static readonly string[] AddableItemTypes =
        ["paragraph", "text_input", "text_area", "checkbox", "date", "telephone", "email", "radio", "list"];

    // Items without an input, which need no infosys_id
    public static readonly string[] TextItemTypes = ["paragraph", "list"];

    // Items with choices ("Tilføj Valgmulighed"; the previous system's editor only offered it for radio, a typo, fixed 2026-12-05)
    public static readonly string[] OptionItemTypes = ["radio", "select"];

    // The keys besides the edited ones, per level, as the signup reads them
    public static readonly string[] PageAdvancedKeys = ["display_logic"];

    public static readonly string[] SectionAdvancedKeys =
        ["display_logic", "folding", "require_one", "require_one_if", "section_id", "special_require_error", "disabled"];

    public static readonly string[] ItemAdvancedKeys =
    [
        "display_logic", "required_if", "excludes", "autocomplete", "equals", "errors", "maxlength", "no_load",
        "no_submit", "range", "text_id", "digits_only",
    ];

    public static readonly string[] OptionAdvancedKeys = ["display_logic", "default"];

    // FVSignupLogic.check_rule
    public static readonly string[] RuleTypes = ["default", "field_compare", "checkbox", "age", "config"];
    public static readonly string[] RuleCompares = ["equals", "not_equals", "greater", "greater_equal", "less", "less_equal"];
    public static readonly string[] DisplayStatuses = ["hidden", "disabled", "normal", "required"];

    public static (bool IsValid, string Error) ValidatePage(SignupPageDefinition page)
    {
        var errors = new List<string>();
        CheckTexts(page.Slug, "slug", errors);
        CheckTexts(page.Title, "title", errors);
        CheckAdvanced(page.Advanced, PageAdvancedKeys, "", errors);

        if (page.Sections == null)
        {
            errors.Add("sections: missing");
        }
        else
        {
            for (var s = 0; s < page.Sections.Count; s++)
            {
                CheckSection(page.Sections[s], $"sections[{s}]", errors);
            }
        }

        return errors.Count == 0 ? (true, string.Empty) : (false, string.Join("\n", errors));
    }

    // The previous system's "Indstillinger" changes one value at a time and can't add or remove keys. A value keeps its kind:
    // text stays text and a number stays a number (the previous system's editor stored numbers as text, fixed 2026-12-05). Values
    // in lists can change too (the previous system's save of them always failed, fixed 2026-12-05).
    public static (bool IsValid, string Error) ValidateConfigValue(JsonNode? current, JsonElement value)
    {
        var currentKind = current?.GetValueKind() ?? JsonValueKind.Null;
        var kind = value.ValueKind is JsonValueKind.True or JsonValueKind.False ? JsonValueKind.True : value.ValueKind;
        var expected = currentKind is JsonValueKind.True or JsonValueKind.False ? JsonValueKind.True : currentKind;

        if (expected is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null)
        {
            return (false, "Only texts, numbers and true/false can be changed");
        }

        return kind == expected ? (true, string.Empty) : (false, $"The value must be {KindName(expected)}");
    }

    private static string KindName(JsonValueKind kind) => kind switch
    {
        JsonValueKind.String => "a text",
        JsonValueKind.Number => "a number",
        _ => "true or false",
    };

    private static void CheckSection(SignupSectionDefinition section, string path, List<string> errors)
    {
        if (section.Headline != null)
        {
            CheckTexts(section.Headline, $"{path}.headline", errors);
        }

        if (section.Module != null && string.IsNullOrWhiteSpace(section.Module))
        {
            errors.Add($"{path}.module: empty");
        }

        CheckAdvanced(section.Advanced, SectionAdvancedKeys, path, errors);

        if (section.Items == null)
        {
            return;
        }

        for (var i = 0; i < section.Items.Count; i++)
        {
            CheckItem(section.Items[i], $"{path}.items[{i}]", errors);
        }
    }

    private static void CheckItem(SignupItemDefinition item, string path, List<string> errors)
    {
        if (item.Type == null || !ItemTypes.Contains(item.Type))
        {
            errors.Add($"{path}.type: must be one of {string.Join(", ", ItemTypes)}");
        }

        CheckTexts(item.Text, $"{path}.text", errors);

        if (item.Type != null && !TextItemTypes.Contains(item.Type) && string.IsNullOrWhiteSpace(item.FieldKey))
        {
            errors.Add($"{path}: an input needs a field key");
        }

        if (item.Options != null)
        {
            if (item.Type == null || !OptionItemTypes.Contains(item.Type))
            {
                errors.Add($"{path}.options: only radio and select items have options");
            }

            for (var o = 0; o < item.Options.Count; o++)
            {
                CheckOption(item.Options[o], $"{path}.options[{o}]", errors);
            }
        }

        if (item.Type != "text_input" && item.Advanced?.ContainsKey("digits_only") == true)
        {
            errors.Add($"{path}.digits_only: can only be used on text input");
        }

        CheckAdvanced(item.Advanced, ItemAdvancedKeys, path, errors);
    }

    private static void CheckOption(SignupOptionDefinition option, string path, List<string> errors)
    {
        if (option.Value == null)
        {
            errors.Add($"{path}.value: missing");
        }

        CheckTexts(option.Text, $"{path}.text", errors);
        CheckAdvanced(option.Advanced, OptionAdvancedKeys, path, errors);
    }

    private static void CheckTexts(SignupTexts? texts, string path, List<string> errors)
    {
        if (texts?.English == null || texts.Danish == null)
        {
            errors.Add($"{path}: needs both \"en\" and \"da\"");
        }
    }

    private static void CheckAdvanced(
        Dictionary<string, JsonElement>? advanced, string[] allowed, string path, List<string> errors)
    {
        if (advanced == null)
        {
            return;
        }

        foreach (var (key, value) in advanced)
        {
            var at = path.Length == 0 ? key : $"{path}.{key}";
            if (!allowed.Contains(key))
            {
                errors.Add($"{at}: unknown key; allowed here: {string.Join(", ", allowed)}");
                continue;
            }

            var error = CheckAdvancedValue(key, value, at);
            if (error != null)
            {
                errors.Add(error);
            }
        }
    }

    private static string? CheckAdvancedValue(string key, JsonElement value, string at) => key switch
    {
        "display_logic" => CheckRules(value, at, displayStatus: true),
        "required_if" => value.ValueKind == JsonValueKind.Array
            ? CheckRules(value, at, displayStatus: false)
            : CheckRule(value, at, displayStatus: false),
        "require_one_if" => CheckRequireOneIf(value, at),
        "excludes" => IsText(value) || IsTextList(value) ? null : $"{at}: must be a field key or a list of field keys",
        "require_one" => IsTextList(value) ? null : $"{at}: must be a list of field keys",
        "section_id" or "special_require_error" or "text_id" or "equals" =>
            IsText(value) ? null : $"{at}: must be a text",
        "folding" => CheckFolding(value, at),
        "autocomplete" => CheckAutocomplete(value, at),
        "errors" => CheckErrors(value, at),
        "maxlength" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var length) && length > 0
            ? null
            : $"{at}: must be a whole number above 0",
        "no_load" or "no_submit" or "default" or "disabled" or "digits_only" =>
            IsTrueOrFalse(value) ? null : $"{at}: must be true or false",
        "range" => CheckRange(value, at),
        _ => null,
    };

    // A list of display rules; the last one that matches decides (FVSignupLogic.update_display_status)
    private static string? CheckRules(JsonElement value, string at, bool displayStatus)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return $"{at}: must be a list of rules";
        }

        var index = 0;
        foreach (var rule in value.EnumerateArray())
        {
            var error = CheckRule(rule, $"{at}[{index++}]", displayStatus);
            if (error != null)
            {
                return error;
            }
        }

        return null;
    }

    // {"type": …, "status": …, "input": …, "config": …, "compare": …, "value": …}. A display rule's status is a display
    // status; in required_if and require_one_if it may also be true/false, and it is true when left out.
    private static string? CheckRule(JsonElement rule, string at, bool displayStatus)
    {
        if (rule.ValueKind != JsonValueKind.Object)
        {
            return $"{at}: a rule must be an object";
        }

        var type = TextOf(rule, "type");
        if (type == null || !RuleTypes.Contains(type))
        {
            return $"{at}.type: must be one of {string.Join(", ", RuleTypes)}";
        }

        if (rule.TryGetProperty("status", out var status))
        {
            var known = status.ValueKind == JsonValueKind.String && DisplayStatuses.Contains(status.GetString());
            if (!known && (displayStatus || !IsTrueOrFalse(status)))
            {
                return $"{at}.status: must be one of {string.Join(", ", DisplayStatuses)}"
                    + (displayStatus ? "" : " or true/false");
            }
        }
        else if (displayStatus)
        {
            return $"{at}.status: missing";
        }

        if (type is "field_compare" or "checkbox" && string.IsNullOrWhiteSpace(TextOf(rule, "input")))
        {
            return $"{at}.input: missing";
        }

        if (type == "config" && string.IsNullOrWhiteSpace(TextOf(rule, "config")))
        {
            return $"{at}.config: missing";
        }

        if (type is "field_compare" or "age" or "config")
        {
            var compare = TextOf(rule, "compare");
            if (compare == null || !RuleCompares.Contains(compare))
            {
                return $"{at}.compare: must be one of {string.Join(", ", RuleCompares)}";
            }

            if (!rule.TryGetProperty("value", out var compared)
                || compared.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
                    or JsonValueKind.False))
            {
                return $"{at}.value: must be a text, a number or true/false";
            }
        }

        return null;
    }

    // {"rules": [rules], "required": [infosys_ids]}
    private static string? CheckRequireOneIf(JsonElement value, string at)
    {
        if (value.ValueKind != JsonValueKind.Object
            || !value.TryGetProperty("rules", out var rules)
            || !value.TryGetProperty("required", out var required))
        {
            return $"{at}: must have \"rules\" and \"required\"";
        }

        return CheckRules(rules, $"{at}.rules", displayStatus: false)
            ?? (IsTextList(required) ? null : $"{at}.required: must be a list of field keys");
    }

    // {"show": texts, "hide": texts}
    private static string? CheckFolding(JsonElement value, string at) =>
        value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty("show", out var show) && IsTexts(show)
        && value.TryGetProperty("hide", out var hide) && IsTexts(hide)
            ? null
            : $"{at}: must have \"show\" and \"hide\", each with \"en\" and \"da\"";

    // {"list": …, "mode": …, "value": …}
    private static string? CheckAutocomplete(JsonElement value, string at)
    {
        if (value.ValueKind != JsonValueKind.Object || string.IsNullOrWhiteSpace(TextOf(value, "list")))
        {
            return $"{at}: must have a \"list\"";
        }

        foreach (var key in new[] { "mode", "value" })
        {
            if (value.TryGetProperty(key, out var text) && !IsText(text))
            {
                return $"{at}.{key}: must be a text";
            }
        }

        return null;
    }

    // {"<error type>": texts, …}
    private static string? CheckErrors(JsonElement value, string at)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return $"{at}: must be an object of error texts";
        }

        foreach (var error in value.EnumerateObject())
        {
            if (!IsTexts(error.Value))
            {
                return $"{at}.{error.Name}: needs both \"en\" and \"da\"";
            }
        }

        return null;
    }

    // {"start": n, "end": n, "step": n}; the select offers start, start + step, … up to end
    private static string? CheckRange(JsonElement value, string at)
    {
        if (value.ValueKind != JsonValueKind.Object
            || !TryGetInt(value, "start", out var start)
            || !TryGetInt(value, "end", out var end))
        {
            return $"{at}: must have whole numbers \"start\" and \"end\"";
        }

        if (value.TryGetProperty("step", out _) && (!TryGetInt(value, "step", out var step) || step <= 0))
        {
            return $"{at}.step: must be a whole number above 0";
        }

        return end < start ? $"{at}: \"end\" is below \"start\"" : null;
    }

    private static bool TryGetInt(JsonElement value, string name, out int number)
    {
        number = 0;
        return value.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetInt32(out number);
    }

    private static string? TextOf(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool IsText(JsonElement value) => value.ValueKind == JsonValueKind.String;

    private static bool IsTextList(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array && value.EnumerateArray().All(IsText);

    private static bool IsTexts(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty("en", out var english) && IsText(english)
        && value.TryGetProperty("da", out var danish) && IsText(danish);

    // true/false, or the previous system's "true"/"false" texts
    private static bool IsTrueOrFalse(JsonElement value) =>
        value.ValueKind is JsonValueKind.True or JsonValueKind.False
        || (value.ValueKind == JsonValueKind.String && value.GetString() is "true" or "false");
}
