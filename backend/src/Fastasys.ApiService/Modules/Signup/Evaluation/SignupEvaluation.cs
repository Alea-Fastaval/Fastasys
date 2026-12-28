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
        var (participant, outcome, _) = await EvaluateDetailedAsync(signup, language, status, existing, now, ct);
        return (new SignupSubmitResultDto(outcome.Errors, outcome.Categories, outcome.Total, participant.AmountPaid), outcome.HasErrors);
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
