using Fastasys.ApiService.Modules.OrganizerAreas.Contracts;
using System.Text.Json.Nodes;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Food.Contracts;
using Fastasys.ApiService.Modules.Signup.Contracts;
using Fastasys.ApiService.Modules.Signup.Public;
using Fastasys.ApiService.Modules.Tickets.Contracts;
using Fastasys.ApiService.Modules.Wear.Contracts;
using Fastasys.ApiService.ReadProjections.Signup;
using Fastasys.ApiService.ReadProjections.Payments;

namespace Fastasys.ApiService.Modules.Signup.Evaluation;

public sealed class SignupEvaluation(FastasysDbContext db, ITicketCatalog ticketCatalog, IFoodCatalog foodCatalog, IWearCatalog wearCatalog, IActivitySignupFacts activityFacts, IOrganizerAreaFacts areaFacts)
{
    public Task<SignupEngine.Context> ReadContextAsync(SignupStatusDto status, string language, int? participantId, DateTime now, CancellationToken ct) =>
        SignupEngineLoader.LoadAsync(db, ticketCatalog, foodCatalog, wearCatalog, activityFacts, areaFacts, status, language, participantId, now, ct);

    // Share submit's full form and price evaluation, without its password attempt or submission writes.
    public async Task<(SignupSubmitResultDto Result, bool HasErrors)> EvaluateAsync(
        JsonObject signup,
        string language,
        SignupStatusDto status,
        Participant? existing,
        DateTime now,
        CancellationToken ct
    )
    {
        var (participant, outcome, context) = await EvaluateDetailedAsync(signup, language, status, existing, now, ct);
        return (ResultFor(participant, outcome, context), outcome.HasErrors);
    }

    internal static SignupSubmitResultDto ResultFor(Participant participant, SignupEngine.Outcome outcome, SignupEngine.Context context)
    {
        var preparedIds = outcome.Plan.TicketTypeIds.Concat(outcome.Plan.KeptTicketTypeIds).ToHashSet();
        var ticketKinds = context.Tickets.Concat(context.OwnTickets).DistinctBy(ticket => ticket.Id)
            .Where(ticket => preparedIds.Contains(ticket.Id)).Select(ticket => ticket.Kind);
        var admission = ParticipantCheckoutEligibility.Classify(participant.CategoryId, ticketKinds);
        if (admission == ParticipantAdmissionStatus.Invalid && !outcome.HasErrors)
            outcome.Errors["practical"] = new JsonArray(new JsonObject { ["type"] = "admission_invalid" });
        var juniorAdmission = admission switch
        {
            ParticipantAdmissionStatus.JuniorReserve => "reserve",
            ParticipantAdmissionStatus.JuniorAccepted => "accepted",
            _ => null,
        };
        return new(outcome.Errors, outcome.Categories, outcome.Total, participant.AmountPaid, juniorAdmission);
    }

    internal async Task<(Participant Participant, SignupEngine.Outcome Outcome, SignupEngine.Context Context)> EvaluateDetailedAsync(
        JsonObject signup, string language, SignupStatusDto status, Participant? existing, DateTime now, CancellationToken ct)
    {
        var context = await ReadContextAsync(status, language, existing?.Id, now, ct);
        if (existing != null)
            context = SignupPrefill.ForEdit(context, existing);

        var participant = existing ?? new Participant();
        return (participant, SignupEngine.Apply(signup, context, participant), context);
    }
}
