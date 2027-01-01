using Fastasys.Modules.Signup;
using Fastasys.ApiService.Modules.Signup.Forms;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Fastasys.Tests.testHelpers;

namespace Fastasys.Tests;

// The signup form's pages and config modules (the previous system's "Tilpas sider" and "Indstillinger", agreed 2026-12-05): seeded
// from the previous system's files, checked by SignupFormRules, edited by signup_form_edit.
public class SignupFormTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    private const string Url = "/api/management/signup-form";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] SeededPages =
    [
        "activity", "confirm", "entry", "extra", "food", "junior", "organizer", "practical", "together", "wear", "welcome",
    ];

    private static readonly string[] SeededConfigModules =
        ["activities", "food", "hero", "main", "payment", "storage", "submit", "wear"];

    // ---- Seed ----

    [Fact]
    public void EverySeededPagePassesTheChecks_AndKeepsItsContent()
    {
        var pages = SignupFormSeed.ReadResources("pages");
        Assert.Equal(SeededPages, pages.Select(page => page.Key));

        foreach (var (key, json) in pages)
        {
            var stored = JsonNode.Parse(SignupFormSeed.PageFromSeed(key, json));

            // Everything in the file is kept; only the previous system's "true" texts and number option values change
            var expected = JsonNode.Parse(json)!;
            NormalizeLegacyValues(expected);
            Assert.True(JsonNode.DeepEquals(expected, stored), $"The seeded page {key} lost or changed content");
        }
    }

    [Fact]
    public void SeededPages_StoreTrueTextsAsTrue_AndNumberOptionValuesAsTexts()
    {
        var json = PageJson(
            items: """
                {"type": "radio", "text": {"en": "Choose", "da": "Vælg"}, "infosys_id": "choice", "required": "true",
                 "disabled": "false", "options": [{"value": 0, "text": {"en": "No", "da": "Nej"}},
                 {"value": "1", "text": {"en": "Yes", "da": "Ja"}}]},
                {"type": "checkbox", "text": {"en": "Tick", "da": "Kryds"}, "infosys_id": "tick", "disabled": true}
                """
        );

        var stored = JsonNode.Parse(SignupFormSeed.PageFromSeed("test", json))!;
        var items = stored["sections"]![0]!["items"]!.AsArray();

        Assert.Equal(JsonValueKind.True, items[0]!["required"]!.GetValueKind());
        Assert.False(items[0]!.AsObject().ContainsKey("disabled"));
        Assert.Equal("0", items[0]!["options"]![0]!["value"]!.GetValue<string>());
        Assert.Equal("1", items[0]!["options"]![1]!["value"]!.GetValue<string>());
        Assert.Equal(JsonValueKind.True, items[1]!["disabled"]!.GetValueKind());
        Assert.False(items[1]!.AsObject().ContainsKey("required"));

        // æ, ø and å are stored as they are
        Assert.Contains("\"Vælg\"", SignupFormSeed.PageFromSeed("test", json));
    }

    [Fact]
    public void AnInvalidSeededPageStopsTheSeed()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            SignupFormSeed.PageFromSeed("broken", PageJson(items: """{"type": "slider", "text": {"en": "", "da": ""}}"""))
        );
        Assert.Contains("broken", exception.Message);
        Assert.Contains("sections[0].items[0].type", exception.Message);
    }

    [Fact]
    public void SeededConfig_TurnsMainsNumberTextsIntoNumbers_AndKeepsTheRestAndTheKeyOrder()
    {
        var modules = SignupFormSeed.ReadResources("config");
        Assert.Equal(SeededConfigModules, modules.Select(module => module.Key));

        foreach (var (key, json) in modules)
        {
            var original = JsonNode.Parse(json)!.AsObject();
            var stored = JsonNode.Parse(SignupFormSeed.ConfigFromSeed(json))!.AsObject();
            Assert.Equal(original.Select(p => p.Key), stored.Select(p => p.Key));

            if (key != "main")
            {
                Assert.True(JsonNode.DeepEquals(original, stored), $"The seeded config {key} changed");
            }
        }

        var main = JsonNode.Parse(SignupFormSeed.ConfigFromSeed(modules.Single(m => m.Key == "main").Json))!;
        foreach (var (name, number) in new[]
        {
            ("age_young", 21), ("age_kid", 15), ("max_financial_support", 88), ("max_bus_tickets", 0),
            ("max_junior_tickets", 60), ("max_junior_reserve", 10),
        })
        {
            Assert.Equal(JsonValueKind.Number, main[name]!.GetValueKind());
            Assert.Equal(number, main[name]!.GetValue<int>());
        }

        // Texts that aren't numbers stay texts
        Assert.Equal("birthdate", main["birth"]!.GetValue<string>());
        Assert.Equal("Feltet må ikke være tomt", main["errors"]!["required"]!["da"]!.GetValue<string>());
    }

    [Fact]
    public void Seed_FillsEachEmptyTableOnce()
    {
        using var db = NewDb();
        SignupFormSeed.Seed(new SignupFormData(db));

        Assert.Equal(SeededPages, db.SignupFormPages.Select(p => p.Key).AsEnumerable().Order(StringComparer.Ordinal));
        Assert.Equal(
            SeededConfigModules,
            db.SignupConfigModules.Select(m => m.Key).AsEnumerable().Order(StringComparer.Ordinal)
        );
        Assert.All(db.SignupFormPages, page => Assert.Equal(0, page.Revision));

        // After that the editor owns the content: seeding again changes nothing
        var welcome = db.SignupFormPages.Single(p => p.Key == "welcome");
        welcome.Definition = PageJson();
        db.SignupConfigModules.Remove(db.SignupConfigModules.Single(m => m.Key == "hero"));
        db.SaveChanges();

        SignupFormSeed.Seed(new SignupFormData(db));
        Assert.Equal(PageJson(), db.SignupFormPages.Single(p => p.Key == "welcome").Definition);
        Assert.False(db.SignupConfigModules.Any(m => m.Key == "hero"));
    }

    // ---- Page checks ----

    public static TheoryData<string, string, string?> PageChecks() =>
        new()
        {
            { "a valid page", PageJson(), null },
            { "a paragraph needs no infosys_id", PageJson(items: Item("paragraph", id: null)), null },
            { "a list needs no infosys_id", PageJson(items: Item("list", id: null)), null },
            {
                "a select may have options (the previous system's editor couldn't add them; fixed)",
                PageJson(items: Item("select", extra: $", \"options\": [{Option}]")),
                null
            },
            { "an input needs an infosys_id", PageJson(items: Item("text_input", id: null)), "sections[0].items[0]: an input needs a field key" },
            { "an empty infosys_id", PageJson(items: Item("email", id: " ")), "sections[0].items[0]: an input needs a field key" },
            { "an unknown type", PageJson(items: Item("slider")), "sections[0].items[0].type: must be one of paragraph," },
            { "a missing type", PageJson(items: """{"text": {"en": "", "da": ""}, "infosys_id": "x"}"""), "sections[0].items[0].type: must be one of" },
            {
                "options on a checkbox",
                PageJson(items: Item("checkbox", extra: $", \"options\": [{Option}]")),
                "sections[0].items[0].options: only radio and select items have options"
            },
            {
                "an option without a value",
                PageJson(items: Item("radio", extra: """, "options": [{"text": {"en": "A", "da": "A"}}]""")),
                "sections[0].items[0].options[0].value: missing"
            },
            {
                "an option without Danish",
                PageJson(items: Item("radio", extra: """, "options": [{"value": "a", "text": {"en": "A"}}]""")),
                "sections[0].items[0].options[0].text: needs both \"en\" and \"da\""
            },
            { "an item without English", PageJson(items: """{"type": "email", "text": {"da": "E-mail"}, "infosys_id": "email"}"""), "sections[0].items[0].text: needs both" },
            { "a title without Danish", PageJson(title: """{"en": "Page"}"""), "title: needs both \"en\" and \"da\"" },
            { "a page without a slug", PageJson(slug: null), "slug: needs both" },
            { "a headline without English", PageJson(section: "\"headline\": {\"da\": \"Sektion\"}, "), "sections[0].headline: needs both" },
            { "a section without a headline", PageJson(section: ""), null },
            { "an empty module", PageJson(section: "\"module\": \"\", "), "sections[0].module: empty" },
            { "a module", PageJson(section: "\"module\": \"food\", "), null },
            {
                "a page without sections",
                """{"slug": {"en": "p", "da": "p"}, "title": {"en": "P", "da": "P"}, "order": 1}""",
                "sections: missing"
            },
            { "an unknown item key", PageJson(items: Item("text_input", extra: """, "colour": "red" """)), "sections[0].items[0].colour: unknown key; allowed here: display_logic," },
            { "a section key on a page", PageJson(page: """, "folding": {} """), "folding: unknown key; allowed here: display_logic" },
            { "an option key on an item", PageJson(items: Item("text_input", extra: """, "default": true """)), "sections[0].items[0].default: unknown key" },

            // display_logic: a list of rules with a display status (FVSignupLogic.check_rule)
            { "display rules", PageJson(items: Item("text_input", extra: $", \"display_logic\": [{DefaultHidden}, {AgeRule}, {ConfigRule}, {CompareRule}, {CheckboxRule}]")), null },
            { "a display rule that isn't a list", PageJson(items: Item("text_input", extra: $", \"display_logic\": {DefaultHidden}")), "sections[0].items[0].display_logic: must be a list of rules" },
            {
                "an unknown display status",
                PageJson(items: Item("text_input", extra: """, "display_logic": [{"type": "default", "status": "invisible"}]""")),
                "sections[0].items[0].display_logic[0].status: must be one of hidden, disabled, normal, required"
            },
            {
                "true/false as a display status",
                PageJson(items: Item("text_input", extra: """, "display_logic": [{"type": "default", "status": true}]""")),
                "sections[0].items[0].display_logic[0].status: must be one of hidden, disabled, normal, required"
            },
            {
                "a display rule without a status",
                PageJson(page: """, "display_logic": [{"type": "default"}]"""),
                "display_logic[0].status: missing"
            },
            {
                "an unknown rule type",
                PageJson(items: Item("text_input", extra: """, "display_logic": [{"type": "weather", "status": "hidden"}]""")),
                "sections[0].items[0].display_logic[0].type: must be one of default, field_compare, checkbox, age, config"
            },
            {
                "a config rule without its config",
                PageJson(items: Item("text_input", extra: """, "display_logic": [{"type": "config", "status": "hidden", "compare": "equals", "value": 1}]""")),
                "sections[0].items[0].display_logic[0].config: missing"
            },
            {
                "a field compare without its input",
                PageJson(items: Item("text_input", extra: """, "display_logic": [{"type": "field_compare", "status": "hidden", "compare": "equals", "value": "x"}]""")),
                "sections[0].items[0].display_logic[0].input: missing"
            },
            {
                "an unknown compare",
                PageJson(items: Item("text_input", extra: """, "display_logic": [{"type": "age", "status": "hidden", "compare": "about", "value": 18}]""")),
                "sections[0].items[0].display_logic[0].compare: must be one of equals, not_equals, greater, greater_equal, less, less_equal"
            },
            {
                "a compared value that is a list",
                PageJson(items: Item("text_input", extra: """, "display_logic": [{"type": "age", "status": "hidden", "compare": "less", "value": [18]}]""")),
                "sections[0].items[0].display_logic[0].value: must be a text, a number or true/false"
            },
            { "a checkbox rule needs only its input", PageJson(items: Item("text_input", extra: $", \"display_logic\": [{CheckboxRule}]")), null },

            // required_if: one rule or a list; its status may be true/false, or left out (true)
            { "required_if as one rule", PageJson(items: Item("text_input", extra: """, "required_if": {"type": "checkbox", "input": "other"}""")), null },
            { "required_if with false", PageJson(items: Item("text_input", extra: """, "required_if": [{"type": "checkbox", "input": "other", "status": false}]""")), null },
            { "required_if with a display status", PageJson(items: Item("text_input", extra: """, "required_if": [{"type": "default", "status": "required"}]""")), null },
            {
                "required_if with an unknown status",
                PageJson(items: Item("text_input", extra: """, "required_if": {"type": "default", "status": "maybe"}""")),
                "sections[0].items[0].required_if.status: must be one of hidden, disabled, normal, required or true/false"
            },

            // Section keys
            {
                "require_one and require_one_if",
                PageJson(section: $"\"require_one\": [\"a\", \"b\"], \"require_one_if\": {{\"rules\": [{CheckboxRule}], \"required\": [\"a\"]}}, \"special_require_error\": \"one_day\", \"section_id\": \"days\", "),
                null
            },
            { "require_one_if without its required list", PageJson(section: $"\"require_one_if\": {{\"rules\": [{CheckboxRule}]}}, "), "sections[0].require_one_if: must have \"rules\" and \"required\"" },
            { "require_one with a number", PageJson(section: "\"require_one\": [\"a\", 2], "), "sections[0].require_one: must be a list of field keys" },
            { "folding", PageJson(section: $"\"folding\": {{\"show\": {Texts}, \"hide\": {Texts}}}, "), null },
            { "folding without hide", PageJson(section: $"\"folding\": {{\"show\": {Texts}}}, "), "sections[0].folding: must have \"show\" and \"hide\", each with \"en\" and \"da\"" },
            { "a disabled section", PageJson(section: "\"disabled\": \"true\", "), null },

            // Item keys
            { "excludes as one id", PageJson(items: Item("checkbox", extra: """, "excludes": "other" """)), null },
            { "excludes as a list", PageJson(items: Item("checkbox", extra: """, "excludes": ["a", "b"] """)), null },
            { "excludes as a number", PageJson(items: Item("checkbox", extra: """, "excludes": 3 """)), "sections[0].items[0].excludes: must be a field key or a list of field keys" },
            { "a range", PageJson(items: Item("select", extra: """, "range": {"start": 0, "end": 10, "step": 2} """)), null },
            { "a range without a step", PageJson(items: Item("select", extra: """, "range": {"start": 1, "end": 1} """)), null },
            { "a range that ends before it starts", PageJson(items: Item("select", extra: """, "range": {"start": 5, "end": 4} """)), "sections[0].items[0].range: \"end\" is below \"start\"" },
            { "a range with step 0", PageJson(items: Item("select", extra: """, "range": {"start": 0, "end": 4, "step": 0} """)), "sections[0].items[0].range.step: must be a whole number above 0" },
            { "a range without an end", PageJson(items: Item("select", extra: """, "range": {"start": 0} """)), "sections[0].items[0].range: must have whole numbers \"start\" and \"end\"" },
            { "a maxlength", PageJson(items: Item("text_input", extra: """, "maxlength": 50 """)), null },
            { "a maxlength of 0", PageJson(items: Item("text_input", extra: """, "maxlength": 0 """)), "sections[0].items[0].maxlength: must be a whole number above 0" },
            { "error texts", PageJson(items: Item("text_input", extra: $", \"errors\": {{\"required\": {Texts}}}")), null },
            { "an error text without Danish", PageJson(items: Item("text_input", extra: """, "errors": {"required": {"en": "Missing"}} """)), "sections[0].items[0].errors.required: needs both \"en\" and \"da\"" },
            { "autocomplete", PageJson(items: Item("text_input", extra: """, "autocomplete": {"list": "countries", "mode": "strict", "value": "code"} """)), null },
            { "autocomplete without a list", PageJson(items: Item("text_input", extra: """, "autocomplete": {"mode": "strict"} """)), "sections[0].items[0].autocomplete: must have a \"list\"" },
            { "no_load and no_submit", PageJson(items: Item("text_input", extra: """, "no_load": true, "no_submit": "true" """)), null },
            { "no_submit as yes", PageJson(items: Item("text_input", extra: """, "no_submit": "yes" """)), "sections[0].items[0].no_submit: must be true or false" },
            { "text_id and equals", PageJson(items: Item("email", extra: """, "text_id": "email_text", "equals": "email" """)), null },

            // Option keys
            { "a default option", PageJson(items: Item("radio", extra: """, "options": [{"value": "a", "text": {"en": "A", "da": "A"}, "default": "true"}]""")), null },
            {
                "a default option as yes",
                PageJson(items: Item("radio", extra: """, "options": [{"value": "a", "text": {"en": "A", "da": "A"}, "default": "yes"}]""")),
                "sections[0].items[0].options[0].default: must be true or false"
            },
            {
                "several errors at once",
                PageJson(title: """{"en": "Page"}""", items: Item("slider", id: null)),
                "title: needs both \"en\" and \"da\"\nsections[0].items[0].type"
            },
        };

    [Theory]
    [MemberData(nameof(PageChecks))]
    public void ValidatePage_ChecksTheShapeTheSignupReads(string description, string json, string? error)
    {
        var (isValid, message) = SignupFormRules.ValidatePage(SignupFormJson.ParsePage(json));

        if (error == null)
        {
            Assert.True(isValid, $"{description}: {message}");
            Assert.Equal(string.Empty, message);
        }
        else
        {
            Assert.False(isValid, description);
            Assert.Contains(error, message);
        }
    }

    [Theory]
    [InlineData("\"yes\"")]
    [InlineData("1")]
    public void Required_MustBeTrueOrFalse(string required)
    {
        var json = PageJson(items: Item("text_input", extra: $", \"required\": {required}"));
        Assert.Throws<JsonException>(() => SignupFormJson.ParsePage(json));
    }

    // ---- Config values ----

    private const string Config = """
        {"age_young": 21, "birth": "birthdate", "open": true, "categories": {"rpg": {"en": "Roleplay", "da": "Rollespil"}},
         "pages": ["activity", "food"], "nested": [{"value": 1}], "nothing": null}
        """;

    [Theory]
    [InlineData(new[] { "age_young" }, "22", true, "")]
    [InlineData(new[] { "age_young" }, "\"22\"", false, "The value must be a number")]
    [InlineData(new[] { "birth" }, "\"birthday\"", true, "")]
    [InlineData(new[] { "birth" }, "5", false, "The value must be a text")]
    [InlineData(new[] { "open" }, "false", true, "")]
    [InlineData(new[] { "open" }, "\"false\"", false, "The value must be true or false")]
    [InlineData(new[] { "categories", "rpg", "da" }, "\"Rollespil!\"", true, "")]
    [InlineData(new[] { "categories", "rpg" }, "\"Rollespil\"", false, "Only texts, numbers and true/false can be changed")]
    [InlineData(new[] { "categories", "board" }, "\"Brætspil\"", false, "No setting with the path categories::board")]
    [InlineData(new[] { "categories", "rpg", "da", "x" }, "\"x\"", false, "No setting with the path categories::rpg::da::x")]
    [InlineData(new[] { "pages", "1" }, "\"wear\"", true, "")]
    [InlineData(new[] { "pages", "2" }, "\"wear\"", false, "No setting with the path pages::2")]
    [InlineData(new[] { "pages", "01" }, "\"wear\"", false, "No setting with the path pages::01")]
    [InlineData(new[] { "pages", "-1" }, "\"wear\"", false, "No setting with the path pages::-1")]
    [InlineData(new[] { "pages", "first" }, "\"wear\"", false, "No setting with the path pages::first")]
    [InlineData(new[] { "nested", "0", "value" }, "2", true, "")]
    [InlineData(new[] { "nothing" }, "\"x\"", false, "Only texts, numbers and true/false can be changed")]
    [InlineData(new string[0], "1", false, "The path is empty")]
    public void SetConfigValue_ChangesOneValueOfTheSameKind(string[] path, string value, bool isValid, string error)
    {
        var config = SignupFormJson.ParseConfig(Config);
        var before = config.ToJsonString();

        var result = SignupFormController.SetConfigValue(config, path, JsonDocument.Parse(value).RootElement);

        Assert.Equal((isValid, error), result);
        if (!isValid)
        {
            Assert.Equal(before, config.ToJsonString());
            return;
        }

        // The value changed in place: the keys keep their order
        JsonNode? node = config;
        foreach (var segment in path)
        {
            node = node is JsonArray array ? array[int.Parse(segment)] : node![segment];
        }

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(value), node));
        Assert.Equal(
            ["age_young", "birth", "open", "categories", "pages", "nested", "nothing"],
            config.Select(p => p.Key)
        );
    }

    // ---- Controller ----

    [Fact]
    public void OriginalSignupAdminFieldTypesStillRoundTrip()
    {
        var items = string.Join(",", new[]
        {
            Item("paragraph", id: null),
            Item("text_input", "name"),
            Item("text_area", "note"),
            Item("checkbox", "agree"),
            Item("date", "date"),
            Item("telephone", "phone"),
            Item("email", "email"),
            Item("radio", "choice", $""", "options": [{Option}]"""),
            Item("select", "dropdown", $""", "options": [{Option}]"""),
            Item("list", id: null),
        });
        var original = SignupFormJson.ParsePage(PageJson(items));
        Assert.True(SignupFormRules.ValidatePage(original).IsValid);
        var saved = SignupFormJson.ParsePage(SignupFormJson.Serialize(original));
        Assert.Equal(original.Title, saved.Title);
        Assert.Equal(original.Sections![0].Headline, saved.Sections![0].Headline);
        Assert.Equal(SignupFormRules.AddableItemTypes, saved.Sections[0].Items!.Select(item => item.Type));
        Assert.Equal("a", saved.Sections[0].Items![7].Options![0].Value);
    }

    [Theory]
    [InlineData("text_input", "true", true)]
    [InlineData("text_input", "false", true)]
    [InlineData("text_input", "1", false)]
    [InlineData("email", "true", false)]
    public void DigitsOnlyAppliesToTextInputAndRequiresABoolean(string type, string rule, bool valid)
    {
        var definition = SignupFormJson.ParsePage(PageJson(Item(type, extra: $""", "digits_only": {rule}""")));
        var result = SignupFormRules.ValidatePage(definition);
        Assert.Equal(valid, result.IsValid);
        if (!valid) Assert.Contains("digits_only", result.Error);
    }

    [Fact]
    public async Task GetPages_ListsThePagesByOrder()
    {
        using var db = NewDb();
        SignupFormSeed.Seed(new SignupFormData(db));

        var pages = Value(await Controller(db).GetPages(Ct));

        Assert.Equal(SeededPages.Length, pages.Count);
        Assert.Equal(pages.OrderBy(p => p.Order).ThenBy(p => p.Key, StringComparer.Ordinal), pages);
        Assert.All(pages, page => Assert.NotNull(page.Title?.Danish));
        Assert.Equal(new SignupTexts { English = "Welcome", Danish = "Velkommen" }, pages[0].Slug);
        Assert.Contains("activities", pages.Single(p => p.Key == "activity").Modules!);
        Assert.Contains("food", pages.Single(p => p.Key == "food").Modules!);
        Assert.Contains("wear", pages.Single(p => p.Key == "wear").Modules!);
    }

    [Theory]
    [InlineData("activity", "activities")]
    [InlineData("food", "food")]
    [InlineData("wear", "wear")]
    [InlineData("together", "hero")]
    public async Task AppendCatalogueSectionPreservesExistingPageAndReportsTheModule(string key, string module)
    {
        using var db = NewDb();
        var original = SignupFormSeed.PageFromSeed(key, PageJson(items: """{"type":"paragraph","text":{"da":"Bevar teksten","en":"Keep text"}}"""));
        db.SignupFormPages.Add(new SignupFormPage { Key = key, Definition = original });
        await db.SaveChangesAsync(Ct);
        var document = JsonNode.Parse(original)!.AsObject();
        document["sections"]!.AsArray().Add(new JsonObject { ["module"] = module });
        var result = Value(await Controller(db).UpdatePage(key, new UpdateSignupFormPageDto
        {
            Revision = 0,
            Definition = JsonSerializer.SerializeToElement(document),
        }, Ct));
        Assert.Equal(1, result.Revision);
        Assert.True(JsonNode.DeepEquals(document, JsonNode.Parse(result.Definition.GetRawText())));
        var list = Value(await Controller(db).GetPages(Ct));
        Assert.Equal([module], Assert.Single(list).Modules);
    }

    [Theory]
    [InlineData("practical")]
    [InlineData("legacy\r\nsynthetic-forged")]
    public async Task UpdatePage_StoresACheckedPage_AndRaisesTheRevision(string key)
    {
        using var db = NewDb();
        db.SignupFormPages.Add(new SignupFormPage { Key = key, Definition = PageJson() });
        await db.SaveChangesAsync(Ct);
        var logger = new RecordingLogger<SignupFormController>();
        var controller = Controller(db, logger);

        var changed = PageJson(items: Item("text_input", extra: """, "required": "true", "maxlength": 20"""));
        var page = Value(await controller.UpdatePage(key, Update(0, changed), Ct));

        Assert.Equal(1, page.Revision);
        Assert.Equal(JsonValueKind.True, page.Definition.GetProperty("sections")[0].GetProperty("items")[0].GetProperty("required").ValueKind);
        Assert.Equal(1, db.SignupFormPages.AsNoTracking().Single().Revision);
        Assert.Equal(SignupFormSeed.PageFromSeed(key, changed), db.SignupFormPages.AsNoTracking().Single().Definition);
        Assert.Equal("Signup page updated to revision 1 by user 42", Assert.Single(logger.Messages));
        Assert.DoesNotContain(key, logger.StructuredValues);

        // A change made from the older revision is refused
        var stale = await controller.UpdatePage(key, Update(0, PageJson()), Ct);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ConflictObjectResult>(stale.Result).StatusCode);
        Assert.Equal(1, db.SignupFormPages.AsNoTracking().Single().Revision);
    }

    [Fact]
    public async Task UpdatePage_RefusesAPageThatFailsTheChecks()
    {
        using var db = NewDb();
        db.SignupFormPages.Add(new SignupFormPage { Key = "practical", Definition = PageJson() });
        await db.SaveChangesAsync(Ct);
        var controller = Controller(db);

        var invalid = await controller.UpdatePage("practical", Update(0, PageJson(items: Item("text_input", id: null))), Ct);
        Assert.Equal(
            "sections[0].items[0]: an input needs a field key",
            Message(Assert.IsType<BadRequestObjectResult>(invalid.Result))
        );

        var notBoolean = await controller.UpdatePage(
            "practical",
            Update(0, PageJson(items: Item("text_input", extra: """, "required": "yes" """))),
            Ct
        );
        Assert.StartsWith("The page could not be read:", Message(Assert.IsType<BadRequestObjectResult>(notBoolean.Result)));

        var notAnObject = await controller.UpdatePage("practical", Update(0, "[]"), Ct);
        Assert.Equal(
            "The page could not be read: A page must be a JSON object",
            Message(Assert.IsType<BadRequestObjectResult>(notAnObject.Result))
        );

        Assert.IsType<NotFoundResult>((await controller.UpdatePage("missing", Update(0, PageJson()), Ct)).Result);
        Assert.Equal(PageJson(), db.SignupFormPages.AsNoTracking().Single().Definition);
        Assert.Equal(0, db.SignupFormPages.AsNoTracking().Single().Revision);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("legacy\r\nsynthetic-forged")]
    public async Task UpdateConfigValue_ChangesOneValue_AndRaisesTheRevision(string key)
    {
        using var db = NewDb();
        db.SignupConfigModules.Add(new SignupConfigModule { Key = key, Definition = SignupFormSeed.ConfigFromSeed(Config) });
        await db.SaveChangesAsync(Ct);
        var logger = new RecordingLogger<SignupFormController>();
        var controller = Controller(db, logger);

        var module = Value(
            await controller.UpdateConfigValue(key, ConfigUpdate(["pages", "0"], "\"junior\""), Ct)
        );

        Assert.Equal(1, module.Revision);
        Assert.Equal("junior", module.Definition.GetProperty("pages")[0].GetString());
        Assert.Contains("\"pages\":[\"junior\",\"food\"]", db.SignupConfigModules.AsNoTracking().Single().Definition);
        Assert.Equal("Signup config updated to revision 1 by user 42", Assert.Single(logger.Messages));
        Assert.DoesNotContain(key, logger.StructuredValues);

        var wrongKind = await controller.UpdateConfigValue(key, ConfigUpdate(["age_young"], "\"21\""), Ct);
        Assert.Equal("The value must be a number", Message(Assert.IsType<BadRequestObjectResult>(wrongKind.Result)));
        Assert.IsType<NotFoundResult>((await controller.UpdateConfigValue("missing", ConfigUpdate(["a"], "1"), Ct)).Result);
        Assert.Equal(1, db.SignupConfigModules.AsNoTracking().Single().Revision);
    }

    [Fact]
    public async Task GetConfig_ListsTheModulesByKey()
    {
        using var db = NewDb();
        SignupFormSeed.Seed(new SignupFormData(db));

        var modules = Value(await Controller(db).GetConfig(Ct));

        Assert.Equal(SeededConfigModules, modules.Select(m => m.Key));
        Assert.Equal(21, modules.Single(m => m.Key == "main").Definition.GetProperty("age_young").GetInt32());
    }

    // ---- Over HTTP ----

    [Theory]
    [InlineData(null, false, HttpStatusCode.Unauthorized)]
    [InlineData("participant_view", false, HttpStatusCode.Forbidden)]
    [InlineData("signup_stats_view", false, HttpStatusCode.Forbidden)]
    [InlineData("signup_form_edit", false, HttpStatusCode.OK)]
    [InlineData("unrelated", true, HttpStatusCode.OK)]
    public async Task TheFormRequiresSignupFormEdit(string? privilege, bool admin, HttpStatusCode expected)
    {
        using var client = await ClientAsync(privilege, admin);

        Assert.Equal(expected, (await client.GetAsync($"{Url}/pages", Ct)).StatusCode);
        Assert.Equal(expected, (await client.GetAsync($"{Url}/config", Ct)).StatusCode);
        if (expected != HttpStatusCode.OK)
        {
            var page = new { revision = 0, definition = JsonNode.Parse(PageJson()) };
            Assert.Equal(expected, (await client.PutAsJsonAsync($"{Url}/pages/welcome", page, Ct)).StatusCode);
            Assert.Equal(expected, (await client.GetAsync($"{Url}/pages/welcome", Ct)).StatusCode);
            var value = new { path = new[] { "age_young" }, value = 30 };
            Assert.Equal(expected, (await client.PutAsJsonAsync($"{Url}/config/main/value", value, Ct)).StatusCode);
            Assert.Equal(expected, (await client.GetAsync($"{Url}/config/main", Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task APageRoundTripsInTheStoredSignupFormat()
    {
        var key = $"t{Guid.NewGuid():N}"[..20];
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
            db.SignupFormPages.Add(new SignupFormPage { Key = key, Definition = PageJson() });
            await db.SaveChangesAsync(Ct);
        }

        using var client = await ClientAsync("signup_form_edit");
        var read = await client.GetFromJsonAsync<JsonObject>($"{Url}/pages/{key}", Ct);
        Assert.Equal(key, read!["key"]!.GetValue<string>());
        Assert.Equal(0, read["revision"]!.GetValue<int>());
        Assert.Equal("name", read["definition"]!["sections"]![0]!["items"]![0]!["infosys_id"]!.GetValue<string>());

        var definition = JsonNode.Parse(PageJson(items: Item("text_input", extra: """, "no_submit": true""")));
        var response = await client.PutAsJsonAsync($"{Url}/pages/{key}", new { revision = 0, definition }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await response.Content.ReadFromJsonAsync<JsonObject>(Ct);
        Assert.Equal(1, saved!["revision"]!.GetValue<int>());
        Assert.True(saved["definition"]!["sections"]![0]!["items"]![0]!["no_submit"]!.GetValue<bool>());

        var stale = await client.PutAsJsonAsync($"{Url}/pages/{key}", new { revision = 0, definition }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(
            "The page was changed by someone else; reload it and make the change again",
            (await stale.Content.ReadFromJsonAsync<JsonObject>(Ct))!["message"]!.GetValue<string>()
        );

        var invalid = JsonNode.Parse(PageJson(items: Item("text_input", id: null)));
        var refused = await client.PutAsJsonAsync($"{Url}/pages/{key}", new { revision = 1, definition = invalid }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(
            "sections[0].items[0]: an input needs a field key",
            (await refused.Content.ReadFromJsonAsync<JsonObject>(Ct))!["message"]!.GetValue<string>()
        );

        var missingRevision = await client.PutAsJsonAsync($"{Url}/pages/{key}", new { definition }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, missingRevision.StatusCode);
    }

    [Theory]
    [InlineData(null, false, 401)]
    [InlineData("participant_view", false, 403)]
    [InlineData("signup_form_edit", false, 200)]
    [InlineData("participant_view", true, 200)]
    public async Task StaffPreviewUsesSignupManagementPolicy(string? privilege, bool admin, int status)
    {
        using var client = await ClientAsync(privilege, admin);
        using var response = await client.GetAsync($"{Url}/preview", Ct);
        Assert.Equal(status, (int)response.StatusCode);
        if (status == 200)
            Assert.True(response.Headers.CacheControl?.NoStore == true);
    }

    [Theory]
    [InlineData(null, false, 401)]
    [InlineData("participant_view", false, 403)]
    [InlineData("signup_form_edit", false, 400)]
    [InlineData("participant_view", true, 400)]
    public async Task StaffPreviewReviewUsesSameAuthorizationBeforeEvaluating(string? privilege, bool admin, int status)
    {
        using var client = await ClientAsync(privilege, admin);
        using var response = await client.PostAsJsonAsync($"{Url}/preview/review", new { signup = new { }, lang = "invalid" }, Ct);
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Theory]
    [InlineData(null, false, 401)]
    [InlineData("participant_view", false, 403)]
    [InlineData("signup_form_edit", false, 400)]
    [InlineData("participant_view", true, 400)]
    public async Task StaffPreviewMailRequiresSignupManagementAndRejectsClientRecipient(string? privilege, bool admin, int status)
    {
        using var client = await ClientAsync(privilege, admin);
        using var response = await client.PostAsJsonAsync($"{Url}/preview/confirmation-email",
            new { signup = new { }, lang = "da", reviewedTotal = 0, attemptId = Guid.NewGuid(), recipient = "not-allowed@example.invalid" }, Ct);
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Theory]
    [InlineData(null, false, 401)]
    [InlineData("participant_view", false, 403)]
    [InlineData("signup_form_edit", false, 400)]
    [InlineData("participant_view", true, 400)]
    public async Task CoreRepairRequiresSignupManagementAndExplicitConfirmation(string? privilege, bool admin, int status)
    {
        using var client = await ClientAsync(privilege, admin);
        using var response = await client.PostAsJsonAsync($"{Url}/repair", new { confirmed = false }, Ct);
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Theory]
    [InlineData(null, false, 401)]
    [InlineData("participant_view", false, 403)]
    [InlineData("signup_form_edit", false, 404)]
    [InlineData("send_participant_email_edit", false, 404)]
    [InlineData("participant_view", true, 404)]
    public async Task SignupConfirmationStatusRequiresTheSpecificStaffPermission(string? privilege, bool admin, int status)
    {
        using var client = await ClientAsync(privilege, admin);
        using var response = await client.GetAsync("/api/management/signup-confirmations/999999/status", Ct);
        Assert.Equal(status, (int)response.StatusCode);
    }

    [Fact]
    public async Task StaffPreviewReadsCurrentPagesInOrderEvenWithSignupClosed()
    {
        await using var db = NewDb();
        var last = JsonNode.Parse(PageJson(title: """{"en":"Latest saved title","da":"Senest gemte titel"}"""))!;
        last["order"] = 20;
        db.SignupFormPages.AddRange(
            new SignupFormPage { Key = "junior", Definition = last.ToJsonString(), Revision = 8 },
            new SignupFormPage { Key = "welcome", Definition = PageJson() }
        );
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();

        var preview = Value(await Controller(db).GetPreview(Ct));
        Assert.Equal(["welcome", "junior"], preview.Select(page => page.Key));
        Assert.Equal("Senest gemte titel", (string?)preview[1].Data["title"]!["da"]);
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Empty(await db.SignupSubmissions.ToListAsync(Ct));
        Assert.Empty(await db.Participants.ToListAsync(Ct));
    }

    // ---- Helpers ----

    private const string Texts = """{"en": "Text", "da": "Tekst"}""";
    private const string Option = """{"value": "a", "text": {"en": "A", "da": "A"}}""";
    private const string DefaultHidden = """{"type": "default", "status": "hidden"}""";
    private const string AgeRule = """{"type": "age", "status": "required", "compare": "less", "value": "config.age_young"}""";
    private const string ConfigRule = """{"type": "config", "status": "disabled", "config": "max_bus_tickets", "compare": "equals", "value": 0}""";
    private const string CompareRule = """{"type": "field_compare", "status": "normal", "input": "country", "compare": "not_equals", "value": "DK"}""";
    private const string CheckboxRule = """{"type": "checkbox", "status": "hidden", "input": "other"}""";

    private static string Item(string type, string? id = "name", string extra = "") =>
        $$"""{"type": "{{type}}", "text": {"en": "Name", "da": "Navn"}{{(id == null ? "" : $", \"infosys_id\": \"{id}\"")}}{{extra}}}""";

    private static string PageJson(
        string? items = null,
        string section = $"\"headline\": {Texts}, ",
        string page = "",
        string? title = """{"en": "Page", "da": "Side"}""",
        string? slug = """{"en": "page", "da": "side"}"""
    ) =>
        "{"
        + (slug == null ? "" : $"\"slug\": {slug}, ")
        + (title == null ? "" : $"\"title\": {title}, ")
        + $"\"order\": 1{page}, \"sections\": [{{{section}\"items\": [{items ?? Item("text_input")}]}}]}}";

    // What PageFromSeed does to the previous system's files: "true" becomes true, "false" is left out, number option values become
    // texts, and "headline": null (welcome.json) is left out, which both the previous system's editor and the signup read the same
    // way (for … in section.headline)
    private static void NormalizeLegacyValues(JsonNode page)
    {
        foreach (var section in page["sections"]!.AsArray())
        {
            if (section!.AsObject().TryGetPropertyValue("headline", out var headline) && headline == null)
            {
                section.AsObject().Remove("headline");
            }

            foreach (var item in section["items"]?.AsArray() ?? [])
            {
                foreach (var flag in new[] { "required", "disabled" })
                {
                    if (item![flag] is JsonNode value)
                    {
                        if (value.ToString() == "true")
                            item[flag] = true;
                        else
                            item.AsObject().Remove(flag);
                    }
                }

                foreach (var option in item!["options"]?.AsArray() ?? [])
                {
                    if (option!["value"] is JsonValue value && value.GetValueKind() == JsonValueKind.Number)
                    {
                        option["value"] = value.ToJsonString();
                    }
                }
            }
        }
    }

    private static UpdateSignupFormPageDto Update(int revision, string json) =>
        new() { Revision = revision, Definition = JsonDocument.Parse(json).RootElement };

    private static UpdateSignupConfigValueDto ConfigUpdate(string[] path, string value) =>
        new() { Path = path, Value = JsonDocument.Parse(value).RootElement };

    private static FastasysDbContext NewDb() =>
        new(new DbContextOptionsBuilder<FastasysDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static SignupFormController Controller(FastasysDbContext db, RecordingLogger<SignupFormController>? logger = null) =>
        new(new SignupFormData(db), logger ?? new RecordingLogger<SignupFormController>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "42")])),
                },
            },
        };

    private static T Value<T>(ActionResult<T> result) =>
        Assert.IsType<T>(Assert.IsType<OkObjectResult>(result.Result).Value, exactMatch: false);

    private static string Message(ObjectResult result) =>
        JsonSerializer.SerializeToElement(result.Value).GetProperty("message").GetString()!;

    private Task<HttpClient> ClientAsync(string? privilege, bool admin = false) =>
        new TestHelper(factory).CreateClientAsync(privilege, admin);
}
