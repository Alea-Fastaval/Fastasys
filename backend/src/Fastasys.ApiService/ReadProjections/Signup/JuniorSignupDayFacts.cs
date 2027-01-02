using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.ReadProjections.Signup;

internal sealed class JuniorSignupDayFacts(FastasysDbContext db, IOptions<ConventionOptions> convention) : IJuniorSignupDaySettings
{
    public async Task<JuniorSignupDaySettings> ReadAsync(CancellationToken ct)
    {
        var effective = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        var definition = await db.SignupConfigModules.AsNoTracking().Where(module => module.Key == SignupPublicContent.ActivitiesConfigKey)
            .Select(module => module.Definition).SingleOrDefaultAsync(ct);
        var cutoff = definition is null ? 0 : SignupPublicContent.NumberOf(SignupFormJson.ParseConfig(definition)["day_cutoff"]);
        return new(effective.Start, effective.End, cutoff);
    }
}
