namespace Fastasys.ApiService.Modules.Payments.Contracts;

// The Pris breakdown box of the previous system participant page (visdeltager.phtml, #prisbreakdown), in DKK. The previous system
// counted whole kroner; Fastasys food prices may have øre, so the amounts do too (agreed 2026-12-05). The previous system shows
// the box to its Read-only roles and in "Betalings mode" too, unlike the other boxes.
// The box shows each field below on its own line, then:
// - "Pris for tilmelding (inklusiv ændringer fra Fastasys)" = SignupTotal (the previous label: "fra tilmeldingssystemet")
// - "Forudbetalt" = AmountPaid - CheckInBalance (what was paid before check-in; agreed 2026-12-08). The previous system showed
//   betalt_beloeb, which check-in sets to the check-in total.
// - "Difference for tilmelding" = SignupTotal - Forudbetalt
// - "Pris for ikke tildelte aktiviteter" = SignedUpActivities - AssignedActivities
// - "Total pris ved check-ind" = CheckInTotal (the previous system: "chek-ind")
// - "Difference ved check-ind (CheckInTotal - Forudbetalt):" = CheckInTotal - Forudbetalt
//
// The fields are Deltagere::calc*, ported in PriceRules and loaded by ParticipantPrices:
// - OriginalPrice, "Oprindelig pris fra tilmelding": deltagere.original_price, the total the signup calculated and
//   stored when it was confirmed (step 9d). It is not part of the totals. It is 0 for a participant who never
//   confirmed a signup, as the previous system showed it (the user, 2026-12-07).
// - Entry, "Indgang + overnatning" (calcEntry): the entrance and sleeping tickets.
// - Food, "Mad" (calcFood): the food orders' portions, with free meals for Økonomisk støtte (PriceRules.Food).
// - Wear, "Wear" (calcWear): UnitPrice × Amount over the wear orders (see ParticipantWearOrderDto).
// - SignedUpActivities, "Aktiviteter" (calcActivities(true)): Activity.Price over the participant's signup wishes
//   to play. Every wish counts, so wishing two runs of a paid activity counts its price twice.
// - AssignedActivities (calcActivities(false)): Activity.Price over the spots of the Aktiviteter box with Role
//   Player, a Brætspilsdesigner's automatic spots included (Deltagere::getPladser, see ParticipantSpots).
// - Neither counts wishes or spots on a cancelled schedule (the user, 2026-12-05; the previous system has no cancellation).
// - Other, "Andet (fest, gebyrer, etc)" (calcOtherStuff): the tickets of kind Other: party, fees, "Rig onkel",
//   mattress and the like.
// - Alea, "Alea" (calcAlea): the Alea membership tickets.
// The previous system's totals also add 300 for each of rig_onkel and hemmelig_onkel (calcRichBastard), with no line in the box.
// Those admin-only columns are not ported; new signups buy "Rig onkel" tickets instead, which are in Other.

public record ParticipantPriceDto(
    decimal OriginalPrice,
    decimal Entry,
    decimal Food,
    decimal Wear,
    decimal SignedUpActivities,
    decimal AssignedActivities,
    decimal Other,
    decimal Alea)
{
    // Deltagere::calcSignupTotal: the price of what the participant signed up for, with activities from their signup
    // wishes. The previous system's online payment and debtor list use it.
    public decimal SignupTotal => Entry + Food + SignedUpActivities + Wear + Alea + Other;

    // Deltagere::calcRealTotal: the same with activities from the seats they were given. The previous system's check-in settles
    // the participant's balance against it.
    public decimal CheckInTotal => Entry + Food + AssignedActivities + Wear + Alea + Other;
}

public interface IPaymentPriceFacts
{
    Task<ParticipantPriceDto> ReadAsync(int participantId, decimal originalPrice, bool financialSupport,
        int? organizerAreaId, int? gameActivityId, CancellationToken ct);
    Task<IReadOnlyDictionary<int, decimal>> ReadActiveSignupPricesAsync(IReadOnlySet<int> financialSupport, CancellationToken ct);
}
