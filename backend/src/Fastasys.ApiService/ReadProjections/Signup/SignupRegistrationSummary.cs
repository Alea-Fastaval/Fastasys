using System.Globalization;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.HeroForce.Contracts;
using Fastasys.ApiService.Modules.Participants.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.ReadProjections.Signup;

/// <summary>Actual confirmed choices, not raw submitted form fields or secrets.</summary>
public sealed class SignupRegistrationSummary(FastasysDbContext db)
{
    public async Task<string> ReadAsync(Participant participant, string language, CancellationToken ct)
    {
        var da = language == "da";
        var culture = CultureInfo.GetCultureInfo(da ? "da-DK" : "en-GB");
        string Text(string? danish, string? english) => Safe(da || string.IsNullOrWhiteSpace(english) ? danish : english);
        string Day(DateOnly date) => date.ToString("ddd d MMM", culture);
        var lines = new List<string> { Text("Navn", "Name") + ": " + Safe(participant.DisplayName()) };
        var id = participant.Id;

        var tickets = await db.ParticipantTickets.AsNoTracking().Where(t => t.ParticipantId == id)
            .OrderBy(t => t.TicketType.Day).ThenBy(t => t.TicketType.Name)
            .Select(t => new { t.TicketType.Name, t.TicketType.Day, t.TicketType.IsAllConvention }).ToListAsync(ct);
        Section(Text("Billetter og overnatning", "Tickets and accommodation"),
            tickets.Select(t => Safe(t.Name) + (t.IsAllConvention ? "" : $" ({Day(t.Day)})")));

        Section(Text("Ønskede sovesale", "Dormitory preferences"), participant.SleepingAreas.Select(area => area switch
        {
            SleepingArea.Regular => Text("Almindelig sovesal", "Standard dormitory"),
            SleepingArea.Sober => Text("Stille- og ædru sovesal", "Quiet and sober dormitory"),
            SleepingArea.Youth => Text("Ungdomssovesal", "Youth dormitory"),
            SleepingArea.Organizer => Text("Arrangørsovesal", "Organizer dormitory"),
            SleepingArea.Family => "FastaFamily",
            _ => "",
        }));

        var meals = await db.ParticipantFoods.AsNoTracking().Where(f => f.ParticipantId == id && f.Quantity > 0)
            .OrderBy(f => f.Date).ThenBy(f => f.FoodType.Name)
            .Select(f => new { f.Date, f.Quantity, f.FoodType.Name, f.FoodType.NameEnglish }).ToListAsync(ct);
        Section(Text("Mad", "Meals"), meals.Select(m => $"{Day(DateOnly.FromDateTime(m.Date))}: {m.Quantity} × {Text(m.Name, m.NameEnglish)}"));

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
        Section("Wear/Merch", wear.Select(w => $"{w.Amount} × {Text(w.NameDanish, w.NameEnglish)}"
            + (w.Attributes.Count > 0 ? $" ({string.Join(", ", w.Attributes.Select(a => Text(a.NameDanish, a.NameEnglish)))})" : "")));

        var wishes = await db.ScheduleSignups.AsNoTracking().Where(w => w.ParticipantId == id)
            .OrderBy(w => w.Schedule.StartTime).ThenBy(w => w.Priority).ThenBy(w => w.ScheduleId)
            .Select(w => new { w.Priority, w.Role, w.Schedule.StartTime, w.Schedule.Activity.Title, w.Schedule.Activity.TitleEnglish }).ToListAsync(ct);
        Section(Text("Aktivitetsønsker (ikke tildelte pladser)", "Activity wishes (not assigned seats)"),
            wishes.Select(w => $"{ConventionTime.LocalFromUtc(DateTime.SpecifyKind(w.StartTime, DateTimeKind.Utc)).ToString("ddd d MMM HH:mm", culture)}: "
                + Text(w.Title, w.TitleEnglish) + " – "
                + (w.Role == RunSeatRole.GameMaster ? Text("Spilleder/regelformidler", "Game master / facilitator") : Text("Prioritet", "Priority") + " " + w.Priority)));

        var availability = await db.ParticipantHeroAvailability.AsNoTracking().Where(h => h.ParticipantId == id)
            .OrderBy(h => h.Date).ThenBy(h => h.Period).Select(h => new { h.Date, h.Period }).ToListAsync(ct);
        Section(Text("Heltestyrkens tilgængelighed (ikke tildelte vagter)", "Volunteer availability (not assigned shifts)"),
            availability.Select(h => $"{Day(h.Date)} – {h.Period switch
            {
                HeroPeriod.Morning => Text("Morgen", "Morning"),
                HeroPeriod.Afternoon => Text("Eftermiddag", "Afternoon"),
                HeroPeriod.Evening => Text("Aften", "Evening"),
                _ => "",
            }}"));

        // The confirmation is not a copy of the complete raw form. Credentials, health/diet notes, private
        // organizer notes and unrelated free text are never sent. A participant can view details in registration.
        var summary = string.Join("\n", lines);
        return summary.Length <= 16000 ? summary : summary[..16000] + "\n" + Text("Se øvrige valg på tilmeldingssiden.", "See remaining choices on your registration page.");

        void Section(string title, IEnumerable<string> values)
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
