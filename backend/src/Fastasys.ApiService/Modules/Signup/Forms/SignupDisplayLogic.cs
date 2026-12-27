using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Fastasys.ApiService.Modules.Signup.Forms;

/// <summary>
/// The signup plugin's form rules (fv-tilmelding scripts/logic.js, FVSignupLogic.check_rule) evaluated on the server,
/// with the plugin's JavaScript semantics. A rule list starts from a status, and the last rule that matches decides
/// (update_display_status): display_logic starts from "normal", required_if and require_one_if from false. The form
/// editor only stores well-formed rules (SignupFormRules).
/// </summary>
public static partial class SignupDisplayLogic
{
    public const string Normal = "normal";
    public const string Hidden = "hidden";
    public const string Disabled = "disabled";

    /// <summary>What the rules read from the signup</summary>
    public interface IForm
    {
        // An input's value as the browser has it (jQuery val()); undefined for an input the form doesn't have
        JsValue ValueOf(string inputId);

        // Whether a checkbox is ticked (jQuery prop('checked'))
        bool IsTicked(string inputId);

        // Whether the participant had the checkbox ticked before this signup: a rule on an item's own tick keeps a
        // choice open for whoever already has it (e.g. financial support after the cap)
        bool WasTicked(string inputId);

        // FVSignup.get_age(): the age at the convention's start, 0 without a valid birth date
        int Age { get; }

        // A value of the main config module (FVSignup.config[key]); undefined when it has none
        JsValue Config(string key);
    }

    /// <summary>
    /// A rule list (or a single rule, as required_if may be) applied to a start status. ownId: the item the rules
    /// belong to; a checkbox rule on the item itself asks whether it was ticked before (IForm.WasTicked).
    /// </summary>
    public static JsValue Evaluate(JsonElement rules, JsValue start, IForm form, string? ownId = null)
    {
        if (rules.ValueKind == JsonValueKind.Object)
        {
            return CheckRule(rules, start, form, ownId);
        }

        var status = start;
        if (rules.ValueKind == JsonValueKind.Array)
        {
            foreach (var rule in rules.EnumerateArray())
            {
                status = CheckRule(rule, status, form, ownId);
            }
        }
        return status;
    }

    // FVSignupLogic.check_rule
    private static JsValue CheckRule(JsonElement rule, JsValue status, IForm form, string? ownId)
    {
        if (rule.ValueKind != JsonValueKind.Object)
        {
            return status;
        }

        // rule.status ?? true
        var ruleStatus =
            rule.TryGetProperty("status", out var given) && given.ValueKind != JsonValueKind.Null
                ? JsValue.From(given)
                : JsValue.True;
        var input = Text(rule, "input") ?? string.Empty;

        JsValue compared;
        switch (Text(rule, "type"))
        {
            case "default":
                return ruleStatus;
            case "field_compare":
                compared = form.ValueOf(input);
                break;
            case "checkbox":
                var ticked = input == ownId ? form.WasTicked(input) : form.IsTicked(input);
                return ticked ? ruleStatus : status;
            case "age":
                compared = JsValue.Of(form.Age);
                break;
            case "config":
                compared = form.Config(Text(rule, "config") ?? string.Empty);
                break;
            default:
                // The plugin logs an unknown type and compares undefined
                compared = JsValue.Undefined;
                break;
        }

        // A value "config.<key>" is that config value
        var value = rule.TryGetProperty("value", out var givenValue) ? JsValue.From(givenValue) : JsValue.Undefined;
        if (value.Text is { } text && ConfigReference().Match(text) is { Success: true } match)
        {
            value = form.Config(match.Groups[1].Value);
        }

        return Text(rule, "compare") switch
        {
            null or "" => JsValue.Null,
            "equals" => JsValue.LooseEquals(compared, value) ? ruleStatus : status,
            "not_equals" => JsValue.LooseEquals(compared, value) ? status : ruleStatus,
            "greater" => JsValue.Compare(compared, value) > 0 ? ruleStatus : status,
            "greater_equal" => JsValue.Compare(compared, value) >= 0 ? ruleStatus : status,
            "less" => JsValue.Compare(compared, value) < 0 ? ruleStatus : status,
            "less_equal" => JsValue.Compare(compared, value) <= 0 ? ruleStatus : status,
            // The plugin logs an unknown comparison and returns null
            _ => JsValue.Null,
        };
    }

    private static string? Text(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    // The plugin's /config.(.+)/: unanchored, and the dot matches any character
    [GeneratedRegex("config.(.+)", RegexOptions.CultureInvariant)]
    private static partial Regex ConfigReference();
}

/// <summary>
/// A JavaScript value as the signup plugin's rules see it: undefined, null, a boolean, a number, a text, or a list or
/// object (which never equals or compares to anything here).
/// </summary>
public readonly partial record struct JsValue
{
    private enum Kind
    {
        Undefined,
        Null,
        Boolean,
        Number,
        String,
        Object,
    }

    private readonly Kind kind;
    private readonly bool boolean;
    private readonly double number;

    public string? Text { get; }

    private JsValue(Kind kind, bool boolean = false, double number = 0, string? text = null)
    {
        this.kind = kind;
        this.boolean = boolean;
        this.number = number;
        Text = text;
    }

    public static readonly JsValue Undefined = new(Kind.Undefined);
    public static readonly JsValue Null = new(Kind.Null);
    public static readonly JsValue True = new(Kind.Boolean, boolean: true);
    public static readonly JsValue False = new(Kind.Boolean, boolean: false);

    public static JsValue Of(string text) => new(Kind.String, text: text);

    public static JsValue Of(double value) => new(Kind.Number, number: value);

    public static JsValue Of(bool value) => value ? True : False;

    public static JsValue From(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => Of(value.GetString()!),
            JsonValueKind.Number => Of(value.GetDouble()),
            JsonValueKind.True => True,
            JsonValueKind.False => False,
            JsonValueKind.Null => Null,
            JsonValueKind.Undefined => Undefined,
            _ => new(Kind.Object),
        };

    public static JsValue From(JsonNode? value) =>
        value switch
        {
            null => Null,
            JsonValue primitive => primitive.GetValueKind() switch
            {
                JsonValueKind.String => Of(primitive.GetValue<string>()),
                JsonValueKind.Number => Of(
                    double.Parse(primitive.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture)
                ),
                JsonValueKind.True => True,
                JsonValueKind.False => False,
                _ => Null,
            },
            _ => new(Kind.Object),
        };

    // value === text
    public bool Is(string text) => kind == Kind.String && Text == text;

    // if (value): false, 0, NaN, "", null and undefined are falsy
    public bool IsTruthy =>
        kind switch
        {
            Kind.Boolean => boolean,
            Kind.Number => number != 0 && !double.IsNaN(number),
            Kind.String => Text!.Length > 0,
            Kind.Object => true,
            _ => false,
        };

    /// <summary>a == b (the abstract equality comparison)</summary>
    public static bool LooseEquals(JsValue a, JsValue b)
    {
        if (a.kind == b.kind)
        {
            return a.kind switch
            {
                Kind.Undefined or Kind.Null => true,
                Kind.Boolean => a.boolean == b.boolean,
                Kind.Number => a.number == b.number,
                Kind.String => string.Equals(a.Text, b.Text, StringComparison.Ordinal),
                _ => false,
            };
        }

        var aNullish = a.kind is Kind.Undefined or Kind.Null;
        var bNullish = b.kind is Kind.Undefined or Kind.Null;
        if (aNullish || bNullish)
        {
            return aNullish && bNullish;
        }
        if (a.kind == Kind.Object || b.kind == Kind.Object)
        {
            return false;
        }
        if (a.kind == Kind.Boolean)
        {
            return LooseEquals(Of(a.ToNumber()), b);
        }
        if (b.kind == Kind.Boolean)
        {
            return LooseEquals(a, Of(b.ToNumber()));
        }

        // A number and a text: the text as a number
        return a.ToNumber() == b.ToNumber();
    }

    /// <summary>
    /// The relational comparison behind &lt;, &gt;, &lt;= and &gt;=: two texts compare by their UTF-16 code units,
    /// anything else as numbers. Null when the values don't compare (NaN), so every operator is false.
    /// </summary>
    public static int? Compare(JsValue a, JsValue b)
    {
        if (a.kind == Kind.String && b.kind == Kind.String)
        {
            return Math.Sign(string.CompareOrdinal(a.Text, b.Text));
        }

        var x = a.ToNumber();
        var y = b.ToNumber();
        return double.IsNaN(x) || double.IsNaN(y) ? null : x.CompareTo(y);
    }

    /// <summary>Number(value)</summary>
    public double ToNumber() =>
        kind switch
        {
            Kind.Null => 0,
            Kind.Boolean => boolean ? 1 : 0,
            Kind.Number => number,
            Kind.String => TextToNumber(Text!),
            _ => double.NaN,
        };

    // Number("…"): blank is 0; decimal, Infinity, and 0x/0o/0b whole numbers; anything else is NaN
    private static double TextToNumber(string text)
    {
        var trimmed = text.Trim().Trim('﻿').Trim();
        if (trimmed.Length == 0)
        {
            return 0;
        }

        switch (trimmed)
        {
            case "Infinity":
            case "+Infinity":
                return double.PositiveInfinity;
            case "-Infinity":
                return double.NegativeInfinity;
        }

        if (trimmed.Length > 2 && trimmed[0] == '0' && char.ToLowerInvariant(trimmed[1]) is 'x' or 'o' or 'b')
        {
            var radix = char.ToLowerInvariant(trimmed[1]) switch
            {
                'x' => 16,
                'o' => 8,
                _ => 2,
            };
            double whole = 0;
            foreach (var digit in trimmed[2..])
            {
                var value = HexDigit(digit);
                if (value < 0 || value >= radix)
                {
                    return double.NaN;
                }
                whole = whole * radix + value;
            }
            return whole;
        }

        return DecimalLiteral().IsMatch(trimmed)
            ? double.Parse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture)
            : double.NaN;
    }

    private static int HexDigit(char digit) =>
        digit switch
        {
            >= '0' and <= '9' => digit - '0',
            >= 'a' and <= 'f' => digit - 'a' + 10,
            >= 'A' and <= 'F' => digit - 'A' + 10,
            _ => -1,
        };

    [GeneratedRegex("^[+-]?([0-9]+\\.?[0-9]*|\\.[0-9]+)([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex DecimalLiteral();
}
