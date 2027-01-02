using System.Globalization;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Fastasys.ApiService.Modules.Signup.Evaluation;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Signup;

/// <summary>Confirmed or server-reviewed choices, not raw submitted form fields or secrets.</summary>
public sealed class SignupRegistrationSummary(FastasysDbContext db)
{
    public async Task<string> ReadAsync(Participant participant, string language, CancellationToken ct)
    {
        var summary = new Summary(language, participant.DisplayName());
        var id = participant.Id;

        var tickets = await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id)
            .OrderBy(t => t.TicketType.Day).ThenBy(t => t.TicketType.Name)
            .Select(t => new { t.TicketType.Name, t.TicketType.Day, t.TicketType.IsAllConvention }).ToListAsync(ct);
        summary.Tickets(tickets.Select(t => (t.Name, t.Day, t.IsAllConvention)));
        summary.SleepingAreas(participant.SleepingAreas);

        var meals = await db.ParticipantFoods.AsNoTracking().Where(f => f.ParticipantId == id && f.Quantity > 0)
            .OrderBy(f => f.Date).ThenBy(f => f.FoodType.Name)
            .Select(f => new { f.Date, f.Quantity, f.FoodType.Name, f.FoodType.NameEnglish }).ToListAsync(ct);
        summary.Meals(meals.Select(m => (DateOnly.FromDateTime(m.Date), m.Quantity, m.Name, m.NameEnglish)));

        var wear = await db.ParticipantWearOrders.AsNoTracking().Where(w => w.ParticipantId == id)
            .OrderBy(w => w.WearPrice.WearType.Position).ThenBy(w => w.Id)
            .Select(w => new
            {
                w.Amount,
                w.WearPrice.WearType.NameDanish,
                w.WearPrice.WearType.NameEnglish,
                Attributes = w.Attributes.OrderBy(a => a.Attribute.Kind).Select(a => new { a.Attribute.NameDanish, a.Attribute.NameEnglish }).ToList()
            })
            .ToListAsync(ct);
        summary.Wear(wear.Select(w => (w.Amount, w.NameDanish, w.NameEnglish,
            w.Attributes.Select(a => (a.NameDanish, a.NameEnglish)))));

        var wishes = await db.ScheduleSignups.AsNoTracking().Where(w => w.ParticipantId == id)
            .OrderBy(w => w.Schedule.StartTime).ThenBy(w => w.Priority).ThenBy(w => w.ScheduleId)
            .Select(w => new { w.Priority, w.Role, w.Schedule.StartTime, w.Schedule.Activity.Title, w.Schedule.Activity.TitleEnglish }).ToListAsync(ct);
        summary.Wishes(wishes.Select(w => (w.StartTime, w.Priority, w.Role, w.Title, w.TitleEnglish)));
        var groupWishes = await db.JuniorSignupGroupWishes.AsNoTracking().Where(w => w.ParticipantId == id)
            .Select(w => new { w.GroupId, w.Group.ConventionDay, w.Priority, w.Role, w.Group.Activity.Title, w.Group.Activity.TitleEnglish })
            .ToListAsync(ct);
        summary.JuniorWishes(groupWishes.Select(w => (w.GroupId, w.ConventionDay, w.Priority, w.Role, w.Title, w.TitleEnglish)));

        var availability = await db.ParticipantHeroAvailability.AsNoTracking().Where(h => h.ParticipantId == id)
            .OrderBy(h => h.Date).ThenBy(h => h.Period).Select(h => new { h.Date, h.Period }).ToListAsync(ct);
        summary.Availability(availability.Select(h => (h.Date, h.Period)));

        return summary.Build();
    }

    // Only catalogue labels, dates, choices and amounts from the validated plan. Never echo the
    // fictional draft's email, personal information or free text in a real test email.
    public async Task<string> ReadReviewedAsync(Participant participant, SignupEngine.Plan plan,
        string language, CancellationToken ct)
    {
        var summary = new Summary(language, language == "da" ? "Fiktiv Testdeltager" : "Fictional Test Participant");
        var ticketIds = plan.TicketTypeIds.Distinct().ToArray();
        var tickets = await db.TicketTypes.AsNoTracking().Where(t => ticketIds.Contains(t.Id))
            .OrderBy(t => t.Day).ThenBy(t => t.Name)
            .Select(t => new { t.Name, t.Day, t.IsAllConvention }).ToListAsync(ct);
        summary.Tickets(tickets.Select(t => (t.Name, t.Day, t.IsAllConvention)));
        summary.SleepingAreas(participant.SleepingAreas);

        var foodIds = plan.Foods.Select(f => f.FoodTypeId).Distinct().ToArray();
        var food = await db.FoodTypes.AsNoTracking().Where(f => foodIds.Contains(f.Id))
            .Select(f => new { f.Id, f.Name, f.NameEnglish }).ToDictionaryAsync(f => f.Id, ct);
        summary.Meals(plan.Foods.GroupBy(f => (f.Date, f.FoodTypeId)).OrderBy(f => f.Key.Date)
            .Where(f => food.ContainsKey(f.Key.FoodTypeId))
            .Select(f => (f.Key.Date, f.Count(), food[f.Key.FoodTypeId].Name, food[f.Key.FoodTypeId].NameEnglish)));

        var priceIds = plan.WearOrders.Select(w => w.WearPriceId).Distinct().ToArray();
        var attributeIds = plan.WearOrders.SelectMany(w => w.AttributeIds).Distinct().ToArray();
        var prices = await db.WearPrices.AsNoTracking().Where(p => priceIds.Contains(p.Id))
            .Select(p => new { p.Id, p.WearType.NameDanish, p.WearType.NameEnglish, p.WearType.Position })
            .ToDictionaryAsync(p => p.Id, ct);
        var attributes = await db.WearAttributes.AsNoTracking().Where(a => attributeIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Kind, a.NameDanish, a.NameEnglish }).ToDictionaryAsync(a => a.Id, ct);
        summary.Wear(plan.WearOrders.Where(w => prices.ContainsKey(w.WearPriceId)).OrderBy(w => prices[w.WearPriceId].Position)
            .Select(w => (w.Amount, prices[w.WearPriceId].NameDanish, prices[w.WearPriceId].NameEnglish,
                w.AttributeIds.Where(attributes.ContainsKey).Select(id => attributes[id]).OrderBy(a => a.Kind)
                    .Select(a => (a.NameDanish, a.NameEnglish)))));

        var runIds = plan.Wishes.Select(w => w.ScheduleId).Distinct().ToArray();
        var runs = await db.Schedules.AsNoTracking().Where(s => runIds.Contains(s.Id))
            .Select(s => new { s.Id, s.StartTime, s.Activity.Title, s.Activity.TitleEnglish }).ToDictionaryAsync(s => s.Id, ct);
        summary.Wishes(plan.Wishes.Where(w => runs.ContainsKey(w.ScheduleId)).OrderBy(w => runs[w.ScheduleId].StartTime).ThenBy(w => w.Priority)
            .Select(w => (runs[w.ScheduleId].StartTime, w.Priority, w.Role, runs[w.ScheduleId].Title, runs[w.ScheduleId].TitleEnglish)));
        var groupIds = plan.JuniorGroupWishes.Select(w => w.GroupId).Distinct().ToArray();
        var groups = await db.JuniorSignupGroups.AsNoTracking().Where(group => groupIds.Contains(group.Id))
            .Select(group => new { group.Id, group.ConventionDay, group.Activity.Title, group.Activity.TitleEnglish })
            .ToDictionaryAsync(group => group.Id, ct);
        summary.JuniorWishes(plan.JuniorGroupWishes.Where(w => groups.ContainsKey(w.GroupId))
            .Select(w => (w.GroupId, groups[w.GroupId].ConventionDay, w.Priority, w.Role,
                groups[w.GroupId].Title, groups[w.GroupId].TitleEnglish)));
        summary.Availability(plan.HeroAvailability.OrderBy(h => h.Date).ThenBy(h => h.Period).Select(h => (h.Date, h.Period)));

        return summary.Build();
    }

    private sealed class Summary(string language, string name)
    {
        private readonly CultureInfo culture = CultureInfo.GetCultureInfo(language == "da" ? "da-DK" : "en-GB");
        private readonly List<string> lines = [(language == "da" ? "Navn" : "Name") + ": " + Safe(name)];
        private string Text(string? danish, string? english) => Safe(language == "da" || string.IsNullOrWhiteSpace(english) ? danish : english);
        private string Day(DateOnly date) => date.ToString("ddd d MMM", culture);

        public void Tickets(IEnumerable<(string Name, DateOnly Day, bool IsAllConvention)> tickets) =>
            Section(Text("Billetter og overnatning", "Tickets and accommodation"),
                tickets.Select(t => Safe(t.Name) + (t.IsAllConvention ? "" : $" ({Day(t.Day)})")));

        public void SleepingAreas(IEnumerable<SleepingArea> areas) =>
            Section(Text("Ønskede sovesale", "Dormitory preferences"), areas.Select(area => area switch
            {
                SleepingArea.Regular => Text("Almindelig sovesal", "Standard dormitory"),
                SleepingArea.Sober => Text("Stille- og ædru sovesal", "Quiet and sober dormitory"),
                SleepingArea.Youth => Text("Ungdomssovesal", "Youth dormitory"),
                SleepingArea.Organizer => Text("Arrangørsovesal", "Organizer dormitory"),
                SleepingArea.Family => "FastaFamily",
                _ => "",
            }));

        public void Meals(IEnumerable<(DateOnly Date, int Quantity, string Name, string NameEnglish)> meals) =>
            Section(Text("Mad", "Meals"), meals.Select(m => $"{Day(m.Date)}: {m.Quantity} × {Text(m.Name, m.NameEnglish)}"));

        public void Wear(IEnumerable<(int Amount, string NameDanish, string NameEnglish, IEnumerable<(string NameDanish, string NameEnglish)> Attributes)> wear) =>
            Section("Wear/Merch", wear.Select(w => $"{w.Amount} × {Text(w.NameDanish, w.NameEnglish)}"
                + (w.Attributes.Any() ? $" ({string.Join(", ", w.Attributes.Select(a => Text(a.NameDanish, a.NameEnglish)))})" : "")));

        public void Wishes(IEnumerable<(DateTime StartTime, int Priority, RunSeatRole Role, string Title, string TitleEnglish)> wishes) =>
            Section(Text("Aktivitetsønsker (ikke tildelte pladser)", "Activity wishes (not assigned seats)"),
                wishes.Select(w => $"{ConventionTime.LocalFromUtc(DateTime.SpecifyKind(w.StartTime, DateTimeKind.Utc)).ToString("ddd d MMM HH:mm", culture)}: "
                    + Text(w.Title, w.TitleEnglish) + " – "
                    + (w.Role == RunSeatRole.GameMaster ? Text("Spilleder/regelformidler", "Game master / facilitator") : Text("Prioritet", "Priority") + " " + w.Priority)));

        public void JuniorWishes(IEnumerable<(int GroupId, DateOnly Day, int Priority, RunSeatRole Role, string Title, string TitleEnglish)> wishes) =>
            Section(Text("Junior-aktivitetsønsker (tid tildeles af Junior)", "Junior activity wishes (time assigned by Junior)"),
                wishes.GroupBy(w => (w.GroupId, w.Day, w.Title, w.TitleEnglish)).OrderBy(group => group.Key.Day)
                    .ThenBy(group => Text(group.Key.Title, group.Key.TitleEnglish))
                    .Select(group => Day(group.Key.Day) + ": " + Text(group.Key.Title, group.Key.TitleEnglish)
                        + " – " + string.Join(" + ", group.OrderBy(w => w.Role)
                            .Select(w => w.Role == RunSeatRole.GameMaster ? Text("Spilleder/regelformidler", "Game master / facilitator")
                                : Text("Prioritet", "Priority") + " " + w.Priority))));

        public void Availability(IEnumerable<(DateOnly Date, HeroPeriod Period)> availability) =>
            Section(Text("Heltestyrkens tilgængelighed (ikke tildelte vagter)", "Volunteer availability (not assigned shifts)"),
                availability.Select(h => $"{Day(h.Date)} – {h.Period switch
                {
                    HeroPeriod.Morning => Text("Morgen", "Morning"),
                    HeroPeriod.Afternoon => Text("Eftermiddag", "Afternoon"),
                    HeroPeriod.Evening => Text("Aften", "Evening"),
                    _ => "",
                }}"));

        public string Build()
        {
            // The confirmation is not a copy of the complete raw form. Credentials, health/diet notes, private
            // organizer notes and unrelated free text are never sent.
            var summary = string.Join("\n", lines);
            return summary.Length <= 16000 ? summary : summary[..16000] + "\n" + Text("Se øvrige valg på tilmeldingssiden.", "See remaining choices on your registration page.");
        }

        private void Section(string title, IEnumerable<string> values)
        {
            var entries = values.Where(value => !string.IsNullOrWhiteSpace(value)).ToList();
            if (entries.Count == 0) return;
            lines.Add("");
            lines.Add(title);
            lines.AddRange(entries.Select(entry => "• " + entry));
        }
    }

    private static string Safe(string? value) => new((value ?? "").Where(c => !char.IsControl(c)).ToArray());
}
