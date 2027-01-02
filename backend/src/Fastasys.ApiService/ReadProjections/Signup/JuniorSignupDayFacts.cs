using Fastasys.ApiService.Data;
using Fastasys.ApiService.Conventions;
using Fastasys.ApiService.Modules.Activities.Contracts;
using Fastasys.ApiService.Modules.Signup.Forms;
using Fastasys.ApiService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.ReadProjections.Signup;

internal sealed class JuniorSignupDayFacts(FastasysDbContext db, IOptions<ConventionOptions> convention) : IJuniorSignupDaySettings, IJuniorSignupSettingsGuard
{
    // Use a dedicated transaction solely for the cross-module lease. Callers hold it before
    // acquiring occurrence/activity locks or writing signup settings, and release after commit.
    public async Task<IAsyncDisposable?> AcquireWriteLeaseAsync(CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return null;
        var connection = new NpgsqlConnection(db.Database.GetConnectionString());
        try
        {
            await connection.OpenAsync(ct);
            await using var command = connection.CreateCommand();
            var transaction = await connection.BeginTransactionAsync(ct);
            command.Transaction = transaction;
            command.CommandText = "SELECT pg_advisory_xact_lock(714250381403)";
            await command.ExecuteNonQueryAsync(ct);
            return new GroupSettingsLease(connection, transaction);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class GroupSettingsLease(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    public async Task<bool> HasDaySensitiveSchedulesAsync(CancellationToken ct) =>
        await db.JuniorSignupGroups.AnyAsync(ct)
        || await db.Schedules.AnyAsync(schedule => schedule.Activity.JuniorSharedSignupPerDay, ct);

    public async Task<bool> PreservesConfiguredGroupDaysAsync(DateOnly? start, DateOnly? end, CancellationToken ct)
    {
        var previous = await ReadAsync(ct);
        if (previous.Start == start && previous.End == end) return true;
        var proposed = new JuniorSignupDaySettings(start, end, previous.Cutoff);
        var groupDays = await db.JuniorSignupGroups.AsNoTracking().Select(group => group.ConventionDay).ToListAsync(ct);
        if (groupDays.Any(day => previous.Includes(day) != proposed.Includes(day))) return false;
        // Include currently out-of-range real occurrences: an expansion must not silently
        // introduce an ungrouped direct wish for an activity in automatic mode.
        var starts = await db.Schedules.AsNoTracking().Where(schedule => schedule.Activity.JuniorSharedSignupPerDay)
            .Select(schedule => schedule.StartTime).ToListAsync(ct);
        return starts.Select(time => ConventionTime.ConventionDayFromStoredUtc(time, previous.Cutoff))
            .All(day => previous.Includes(day) == proposed.Includes(day));
    }

    public async Task<JuniorSignupDaySettings> ReadAsync(CancellationToken ct)
    {
        var effective = await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct);
        var definition = await db.SignupConfigModules.AsNoTracking().Where(module => module.Key == SignupPublicContent.ActivitiesConfigKey)
            .Select(module => module.Definition).SingleOrDefaultAsync(ct);
        var cutoff = definition is null ? 0 : SignupPublicContent.NumberOf(SignupFormJson.ParseConfig(definition)["day_cutoff"]);
        return new(effective.Start, effective.End, cutoff);
    }
}
