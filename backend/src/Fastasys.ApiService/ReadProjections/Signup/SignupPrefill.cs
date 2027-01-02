using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Modules.Activities.Contracts;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Signup;

/// <summary>
/// A participant's signup as the signup form's values (the previous system SignupApiModel::loadSignup), for api/signup/load and as
/// the earlier state an edit is checked against (<see cref="SignupEngine.Context.PreviousValues"/>). The keys are the
/// form's: every item of every page, "" when the participant has nothing for it, and the modules' keys (pronouns,
/// food, hero, activity, wear_orders) in the formats api/signup/submit takes.
///
/// Fixes of the previous system's load: B13, anything that can't be shown is a warning and the rest is still loaded (the previous system
/// answered 400 and the plugin gave up); B19, every value is the text the form has (the previous system's JSON_NUMERIC_CHECK made
/// "0800" the number 800 and dropped a phone number's "+"); the junior contact is read line by line (the previous system's explode
/// made a stray "junior:" key of the last empty line and cut values with a colon).
/// </summary>
public static class SignupPrefill
{
    public sealed record Result(JsonObject Signup, JsonArray Warnings)
    {
        // The values as the browser sends them (wear_orders left out)
        public Dictionary<string, string> Values() =>
            Signup
                .Where(entry => SignupEngine.TextOf(entry.Value) != null)
                .ToDictionary(entry => entry.Key, entry => SignupEngine.TextOf(entry.Value)!, StringComparer.Ordinal);
    }

    // The engine's context for an edit of this participant's signup (loaded with WithSignup)
    public static SignupEngine.Context ForEdit(SignupEngine.Context context, Participant participant)
    {
        var values = Build(participant, context).Values();
        return context with
        {
            PreviousValues = values,
            PreviouslyTicked = values
                .Where(entry => entry.Value == "on")
                .Select(entry => entry.Key)
                .ToHashSet(StringComparer.Ordinal),
            OwnTickets = [.. participant.Tickets.Select(ticket => TicketOptionOf(ticket.TicketType))],
        };
    }

    // The participant with everything Build reads
    public static IQueryable<Participant> WithSignup(IQueryable<Participant> participants) =>
        participants
            .Include(participant => participant.Category)
            .Include(participant => participant.Tickets)
                .ThenInclude(ticket => ticket.TicketType)
            .Include(participant => participant.Foods)
                .ThenInclude(food => food.FoodType)
            .Include(participant => participant.HeroAvailability)
            .Include(participant => participant.Signups)
            .Include(participant => participant.JuniorGroupWishes)
                .ThenInclude(wish => wish.Group).ThenInclude(group => group.Activity)
            .Include(participant => participant.WearOrders)
                .ThenInclude(order => order.WearPrice).ThenInclude(price => price.WearType)
            .Include(participant => participant.WearOrders)
                .ThenInclude(order => order.Attributes)
                    .ThenInclude(attribute => attribute.Attribute)
            .AsSplitQuery();

    public static TicketOption TicketOptionOf(TicketType type) =>
        new(
            type.Id,
            type.Price,
            type.Day,
            type.Kind,
            type.IsAllConvention,
            type.AgeGroup,
            type.IsForAleaMembers,
            type.IsForOrganizers,
            type.IsFastaFamily,
            type.IsOfferedInSignup,
            type.Name
        );

    /// <summary>The participant's signup as the form's values, and warnings for what can't be shown.</summary>
    public static Result Build(Participant participant, SignupEngine.Context context)
    {
        var signup = new JsonObject();
        var warnings = new JsonArray();
        var equals = new List<(string Key, string Other)>();

        // The previous system: every item of every page; a field of the participant gets its value, any other item ""
        foreach (var item in Items(context))
        {
            var key = item.FieldKey!;
            if (key.Contains(':', StringComparison.Ordinal))
            {
                signup[key] = string.Empty;
                continue;
            }

            if (FieldValue(participant, key) is { } value)
            {
                signup[key] = value;
            }
            else if (Advanced(item, "equals") is { ValueKind: JsonValueKind.String } other)
            {
                // The same value as another field (the e-mail's confirmation)
                equals.Add((key, other.GetString()!));
            }
            else if (!IsTrue(item, "no_submit"))
            {
                warnings.Add(new JsonObject { ["type"] = "no_field", ["info"] = $"participant {key}" });
            }
        }
        foreach (var (key, other) in equals)
        {
            signup[key] = SignupEngine.TextOf(signup[other]) ?? FieldValue(participant, other) ?? string.Empty;
        }

        if (participant.SetupHelpMonday || participant.SetupHelpTuesday)
        {
            signup["together:prepare"] = "on";
        }

        // Fastasys: the nickname's part of the form is opened by this checkbox, which isn't sent
        if (participant.Nickname.Length > 0 && Items(context).Any(item => item.FieldKey == "use_nickname"))
        {
            signup["use_nickname"] = "on";
        }

        signup["pronouns"] = participant.Pronouns;
        var hasEntrance = AddTickets(participant, context, signup, warnings);
        AddFood(participant, context, signup, warnings);
        AddHeroAvailability(participant, signup);
        AddWishes(participant, context, signup, warnings);

        foreach (var language in participant.ActivityLanguages)
        {
            signup[$"activity_language:{SignupEngine.LanguageValue(language)}"] = "on";
        }
        foreach (var area in participant.SleepingAreas)
        {
            signup[$"sleeping_area:{SignupEngine.SleepingAreaValue(area)}"] = "on";
        }

        signup["wear_orders"] = WearOrders(participant);
        AddNotes(participant, signup);

        if (hasEntrance && SignupEngine.TextOf(signup["participant"]) == "Juniordeltager")
        {
            signup["junior:plus"] = "on";
        }

        return new Result(signup, warnings);
    }

    // The items of all pages, in the pages' order
    private static IEnumerable<SignupItemDefinition> Items(SignupEngine.Context context) =>
        context
            .Pages.OrderBy(page => page.Value.Order)
            .ThenBy(page => page.Key, StringComparer.Ordinal)
            .SelectMany(page => page.Value.Sections ?? [])
            .SelectMany(section => section.Items ?? [])
            .Where(item => item.FieldKey != null);

    // A field of the participant as the form has it, the reverse of SignupEngine's ApplyField; null when the key isn't a
    // field. A ticked checkbox is "on", an unticked one "" (the previous system: ja and nej).
    public static string? FieldValue(Participant participant, string key) =>
        key switch
        {
            "participant" => CategoryValue(participant),
            "organizer" => Tick(participant.OrganizerAreaId != null),
            // The previous system: the author collection, role for a scenario author and board for a board game designer
            "author" => Tick(
                participant.IsAuthorOrDesigner && participant.OrganizerAreaId == OrganizerAreaIds.ScenarioAuthorId
            ),
            "designer" => Tick(
                participant.IsAuthorOrDesigner && participant.OrganizerAreaId == OrganizerAreaIds.BoardGameDesignerId
            ),
            "fornavn" => participant.FirstName,
            "efternavn" => participant.LastName,
            "adresse1" => participant.AddressLine1,
            "adresse2" => participant.AddressLine2,
            "postnummer" => participant.ZipCode,
            "by" => participant.City,
            "ungdomsskole" => participant.YouthClub,
            "mobiltlf" => participant.PhoneNumber,
            "email" => participant.Email,
            "nickname" => participant.Nickname,
            "country" => participant.CountryCode,
            "birthdate" => participant.BirthDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty,
            "main_lang" => participant.PreferredLanguage == PreferredLanguage.English ? "en" : "da",
            "medbringer_mobil" => Tick(participant.SmsSignup),
            "photo_consent" => Tick(participant.PhotoConsent),
            "junior_gm" => Tick(participant.JuniorGameMaster),
            "supergds" => Tick(participant.SuperHero),
            "supergm" => Tick(participant.SuperGameMaster),
            "super_rules_guide" => Tick(participant.SuperRulesGuide),
            "ready_mandag" => Tick(participant.SetupHelpMonday),
            "ready_tirsdag" => Tick(participant.SetupHelpTuesday),
            "financial_struggle" => Tick(participant.FinancialSupport),
            "gdpr_accept" => Tick(participant.GdprAcceptedAt != null),
            "desired_activities" => Number(participant.DesiredActivities),
            "desired_diy_shifts" => Number(participant.DesiredHeroTasks),
            "gm_max" => Number(participant.MaxGameMasterRuns),
            "rules_guide_max" => Number(participant.MaxRulesGuideGames),
            "work_area" => Number(participant.OrganizerAreaId),
            "knows_fastaval_from" => Number(participant.KnowsFastavalFrom),
            _ => null,
        };

    // The previous system: Arrangør for an organizer category, else the category's name; Fastasys's categories are named Junior and
    // Forældre, so the signup's values are used for them. A category staff gave (Freeloader) is sent by its name, which
    // an edit sends back to keep it.
    private static string CategoryValue(Participant participant)
    {
        if (participant.Category?.IsOrganizer == true)
        {
            return "Arrangør";
        }
        var value = SignupEngine.CategoryByValue.FirstOrDefault(entry => entry.Value == participant.CategoryId).Key;
        return value ?? participant.Category?.Name ?? string.Empty;
    }

    private static string Tick(bool ticked) => ticked ? "on" : string.Empty;

    private static string Number(int? number) => number?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

    // Each ticket as its tick (staff-given ones too, agreed 2026-12-07); the support amounts are 0 without a ticket.
    // Returns whether the participant has an entrance.
    private static bool AddTickets(
        Participant participant,
        SignupEngine.Context context,
        JsonObject signup,
        JsonArray warnings
    )
    {
        signup["misc:extra_support"] = "0";
        signup["misc:secret_support"] = "0";
        var hasEntrance = false;
        foreach (var ticket in participant.Tickets.OrderBy(ticket => ticket.TicketTypeId))
        {
            var type = ticket.TicketType;
            if (SignupEngine.TickOf(TicketOptionOf(type), context.ConventionStart) is { } tick)
            {
                signup[tick.Key] = tick.Value;
                hasEntrance |= tick.Key.StartsWith("entry:", StringComparison.Ordinal);
            }
            // The parent's ticket comes with the participant category; the bank transfer fee isn't in the form
            else if (type.Kind is not (TicketKind.Parent or TicketKind.BankFee))
            {
                warnings.Add(new JsonObject { ["type"] = "unknown_entry", ["info"] = type.Name });
            }
        }
        return hasEntrance;
    }

    // food:<serving id> = <food type id>: the serving of the order's day that has its food type. An inactive food type
    // isn't in the signup and its orders stay when the participant edits (the previous system: hidden), so it isn't shown.
    private static void AddFood(
        Participant participant,
        SignupEngine.Context context,
        JsonObject signup,
        JsonArray warnings
    )
    {
        foreach (var food in participant.Foods.OrderBy(food => food.Date).ThenBy(food => food.FoodTypeId))
        {
            if (food.FoodType?.IsActive == false || context.RetainedFoods.Any(own => own.Order.FoodTypeId == food.FoodTypeId && own.Order.Date.Date == food.Date.Date))
            {
                continue;
            }

            var date = DateOnly.FromDateTime(food.Date);
            var serving = context
                .Servings.Values.Where(serving =>
                    serving.Date == date && serving.FoodTypes.ContainsKey(food.FoodTypeId)
                )
                .OrderBy(serving => serving.Id)
                .FirstOrDefault();
            if (serving == null)
            {
                warnings.Add(
                    new JsonObject
                    {
                        ["type"] = "unknown_food",
                        ["food_type_id"] = food.FoodTypeId,
                        ["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    }
                );
                continue;
            }
            signup[$"food:{serving.Id}"] = food.FoodTypeId.ToString(CultureInfo.InvariantCulture);
        }
    }

    // hero:<date>-<morning|afternoon|evening> and the checkbox that opens the grid. Only availability for any category,
    // which is what the signup gives; one for a category was added by staff and stays when the participant edits.
    private static void AddHeroAvailability(Participant participant, JsonObject signup)
    {
        foreach (
            var availability in participant
                .HeroAvailability.Where(availability => availability.CategoryId == null)
                .OrderBy(availability => availability.Date)
                .ThenBy(availability => availability.Period)
        )
        {
            var date = availability.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            signup[$"hero:{date}-{SignupEngine.HeroPeriodValue(availability.Period)}"] = "on";
            signup["together:hero"] = "on";
        }
    }

    // activity:<schedule id> = the priority, N + 1 for a game master and N + 2 for a game master who also wishes to
    // play (N priorities); a game master wish ticks together:gm, or together:rules on a board game. The previous system added the
    // two numbers, so a game master who wished to play with priority 2 got N + 3, which the form doesn't have; such a
    // wish is shown as N + 2. Only wishes on runs the signup offers are shown; the others stay when the participant
    // edits.
    private static void AddWishes(Participant participant, SignupEngine.Context context, JsonObject signup, JsonArray warnings)
    {
        var choiceCount = context.ChoiceCount;
        foreach (var wishes in participant.Signups.GroupBy(wish => wish.ScheduleId).OrderBy(wishes => wishes.Key))
        {
            if (!context.Runs.TryGetValue(wishes.Key, out var run) || !run.CanSignUp || context.IsGroupedRun(run))
            {
                continue;
            }

            var runsIt = wishes.Any(wish => wish.Role == RunSeatRole.GameMaster);
            var play = wishes.FirstOrDefault(wish => wish.Role == RunSeatRole.Player);
            var choice =
                runsIt && play != null ? choiceCount + 2
                : runsIt ? choiceCount + 1
                : play!.Priority;
            signup[$"activity:{run.Id}"] = choice.ToString(CultureInfo.InvariantCulture);
            if (runsIt)
            {
                signup[run.Type == ActivityType.BoardGame ? "together:rules" : "together:gm"] = "on";
            }
        }
        foreach (var wishes in participant.JuniorGroupWishes.GroupBy(wish => wish.GroupId).OrderBy(wishes => wishes.Key))
        {
            if (!context.JuniorGroups.ContainsKey(wishes.Key))
            {
                var group = wishes.First().Group;
                warnings.Add(new JsonObject
                {
                    ["type"] = "junior_group_retained",
                    ["id"] = $"activity-group:{wishes.Key}",
                    ["day"] = group.ConventionDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["name"] = new JsonObject { ["da"] = group.Activity.Title, ["en"] = group.Activity.TitleEnglish },
                });
                continue;
            }
            var runsIt = wishes.Any(wish => wish.Role == RunSeatRole.GameMaster);
            var play = wishes.FirstOrDefault(wish => wish.Role == RunSeatRole.Player);
            var choice = runsIt && play != null ? choiceCount + 2 : runsIt ? choiceCount + 1 : play!.Priority;
            signup[$"activity-group:{wishes.Key}"] = choice.ToString(CultureInfo.InvariantCulture);
            if (runsIt) signup["together:gm"] = "on";
        }
    }

    // wear_orders: [{id, wear_id, amount, price, price_category, attributes: {kind: attribute id}}] (the previous system: an object
    // by order id); the shape api/signup/submit takes, with the order's id and price
    private static JsonArray WearOrders(Participant participant)
    {
        var orders = new JsonArray();
        foreach (var order in participant.WearOrders.OrderBy(order => order.Id))
        {
            var attributes = new JsonObject();
            foreach (var attribute in order.Attributes.OrderBy(attribute => attribute.Attribute.Kind))
            {
                attributes[attribute.Attribute.Kind.ToString().ToLowerInvariant()] = attribute.AttributeId;
            }
            var line = new JsonObject
            {
                ["id"] = order.Id,
                ["wear_id"] = order.WearPrice.WearTypeId,
                ["amount"] = order.Amount,
                ["price"] = order.WearPrice.Price,
                ["price_category"] = order.WearPrice.ParticipantCategoryId,
                ["attributes"] = attributes,
            };
            if (order.IsReceived)
            {
                line["is_received"] = true;
                line["attribute_ids"] = new JsonArray(order.Attributes.OrderBy(attribute => attribute.AttributeId).Select(attribute => (JsonNode)JsonValue.Create(attribute.AttributeId)!).ToArray());
                line["name"] = new JsonObject { ["da"] = order.WearPrice.WearType.NameDanish, ["en"] = order.WearPrice.WearType.NameEnglish };
                line["attribute_names"] = new JsonArray(order.Attributes.OrderBy(attribute => attribute.Attribute.Kind)
                    .Select(attribute => (JsonNode)new JsonObject { ["da"] = attribute.Attribute.NameDanish, ["en"] = attribute.Attribute.NameEnglish }).ToArray());
            }
            orders.Add(line);
        }
        return orders;
    }

    // note:<name>, and the junior contact (the previous system's note junior_ward, "Navn: …\nTelefon: …\nEmail: …\n") as the junior
    // page's fields
    private static void AddNotes(Participant participant, JsonObject signup)
    {
        (string Key, string? Note)[] notes =
        [
            ("note:comment", participant.CommentNote),
            ("note:gds", participant.HeroForceNote),
            ("note:junior_comment", participant.JuniorComment),
            ("note:sleeping", participant.SleepingNote),
        ];
        foreach (var (key, note) in notes)
        {
            if (note != null)
            {
                signup[key] = note;
            }
        }

        foreach (var line in (participant.JuniorContact ?? string.Empty).Split('\n'))
        {
            var colon = line.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }
            var field = line[..colon] switch
            {
                "Navn" => "junior:contact_name",
                "Telefon" => "junior:contact_number",
                "Email" => "junior:contact_mail",
                _ => null,
            };
            if (field != null)
            {
                signup[field] = line[(colon + 1)..].Trim();
            }
        }
    }

    private static JsonElement? Advanced(SignupItemDefinition item, string name) =>
        item.Advanced != null && item.Advanced.TryGetValue(name, out var value) ? value : null;

    private static bool IsTrue(SignupItemDefinition item, string name) =>
        Advanced(item, name) is { } value
        && (
            value.ValueKind == JsonValueKind.True
            || (value.ValueKind == JsonValueKind.String && value.GetString() == "true")
        );
}
