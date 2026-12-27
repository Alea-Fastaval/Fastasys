using Fastasys.ApiService.Data;
using Fastasys.ApiService.Modules.Participants.CheckIn;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Modules.Participants.CheckIn.LiveUpdates;

public interface ICheckInLiveClient
{
    Task CheckInsChanged();
}

// Dedicated to the authenticated dashboard projection. No client-supplied group names or write methods.
[Authorize(Policy = "CheckInLiveView")]
internal sealed class CheckInLiveHub(FastasysDbContext db, IOptions<ConventionOptions> convention) : Hub<ICheckInLiveClient>
{
    public async Task Subscribe()
    {
        var ct = Context.ConnectionAborted;
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        if (year is null || !int.TryParse(Context.UserIdentifier, out var userId)
            || !await db.Users.AnyAsync(user => user.Id == userId && user.IsActive, ct))
        {
            throw new HubException("Live updates are not available for this session.");
        }

        var group = Group(year.Value, userId);
        if (Context.Items.TryGetValue("check-ins-group", out var previous) && previous is string oldGroup && oldGroup != group)
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, oldGroup, ct);
        await Groups.AddToGroupAsync(Context.ConnectionId, group, ct);
        Context.Items["check-ins-group"] = group;
    }

    internal static string Group(int year, int userId) => FormattableString.Invariant($"check-ins:{year}:{userId}");
}

internal sealed class CheckInLivePublisher(
    FastasysDbContext db,
    IOptions<ConventionOptions> convention,
    IHubContext<CheckInLiveHub, ICheckInLiveClient> hub,
    ILogger<CheckInLivePublisher> logger
) : ICheckInChangePublisher
{
    public async Task PublishAsync()
    {
        // Never fail a committed check-in because an advisory live-view notification could not be sent.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            var ct = timeout.Token;
            var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
            if (year is null) return;
            // Dashboard is available to authenticated staff. Recheck account status each time; a revoked
            // account's existing connection must not keep receiving invalidations.
            var users = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.Id).ToArrayAsync(ct);
            if (users.Length == 0) return;
            await hub.Clients.Groups(users.Select(id => CheckInLiveHub.Group(year.Value, id)).ToList())
                .CheckInsChanged().WaitAsync(ct);
        }
        catch (Exception exception)
        {
            logger.LogWarning("Could not notify live check-in views ({ErrorType}).", exception.GetType().Name);
        }
    }
}
