using System.Globalization;
using System.Security.Claims;
using System.Threading.Channels;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Fastasys.ApiService.ReadProjections.Dashboard;

public interface IDashboardLiveClient
{
    Task DashboardChanged();
    Task DashboardUnavailable();
    Task DashboardResubscribe();
}

[Authorize(AuthenticationSchemes = DashboardLiveTicket.Scheme)]
internal sealed class DashboardLiveHub(
    FastasysDbContext db, IOptions<ConventionOptions> convention, DashboardChangeListener listener
) : Hub<IDashboardLiveClient>
{
    public async Task<bool> Subscribe()
    {
        var ct = Context.ConnectionAborted;
        var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
        if (year is null || !int.TryParse(Context.UserIdentifier, out var userId)
            || !await db.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.IsActive, ct))
            throw new HubException("Dashboard live updates are unavailable.");

        var group = Group(year.Value, userId);
        if (Context.Items.TryGetValue("dashboard-group", out var previous) && previous is string oldGroup && oldGroup != group)
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, oldGroup, ct);
        await Groups.AddToGroupAsync(Context.ConnectionId, group, ct);
        Context.Items["dashboard-group"] = group;
        return listener.IsListening;
    }

    internal static string Group(int year, int userId) => FormattableString.Invariant($"dashboard:{year}:{userId}");
}

// PostgreSQL delivers this empty committed notification to each API process. Each process fans out only to
// its own connections (no backplane); one dedicated non-pooled listener plus a bounded coalescing queue.
internal sealed class DashboardChangeListener(
    IConfiguration configuration, IHostEnvironment environment, IServiceScopeFactory scopes,
    IHubContext<DashboardLiveHub, IDashboardLiveClient> hub, ILogger<DashboardChangeListener> logger
) : BackgroundService
{
    private readonly Channel<bool> pending = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        SingleWriter = false,
        FullMode = BoundedChannelFullMode.DropOldest
    });
    private int listening;
    public bool IsListening => Volatile.Read(ref listening) != 0;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        environment.IsEnvironment("Testing") ? Task.CompletedTask : Task.WhenAll(ListenAsync(stoppingToken), RelayAsync(stoppingToken));

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var connectionString = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("DefaultConnection") ?? throw new InvalidOperationException("Database connection required."))
                {
                    Pooling = false,
                    KeepAlive = 15
                };
                await using var connection = new NpgsqlConnection(connectionString.ConnectionString);
                connection.Notification += (_, args) =>
                {
                    if (args.Channel == "fastasys_dashboard_changed") pending.Writer.TryWrite(true);
                };
                await connection.OpenAsync(ct);
                await using var command = new NpgsqlCommand("LISTEN fastasys_dashboard_changed", connection);
                await command.ExecuteNonQueryAsync(ct);
                Volatile.Write(ref listening, 1);
                pending.Writer.TryWrite(true); // Refresh after reconnect; notifications during downtime are not replayed.
                while (!ct.IsCancellationRequested)
                    await connection.WaitAsync(ct);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Dashboard notification listener unavailable ({ErrorType}).", exception.GetType().Name);
            }
            finally
            {
                Volatile.Write(ref listening, 0);
                pending.Writer.TryWrite(true);
            }
            if (!ct.IsCancellationRequested) await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }

    private async Task RelayAsync(CancellationToken ct)
    {
        int? previousYear = null;
        while (await pending.Reader.WaitToReadAsync(ct))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
            pending.Reader.TryRead(out _);

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
                var convention = scope.ServiceProvider.GetRequiredService<IOptions<ConventionOptions>>();
                var year = (await ConventionOptions.ReadEffectiveAsync(db, convention.Value, ct)).Start?.Year;
                var ids = await db.Users.AsNoTracking().Where(user => user.IsActive).Select(user => user.Id).ToArrayAsync(ct);
                if (ids.Length > 0 && previousYear is { } oldYear && oldYear != year)
                    await hub.Clients.Groups(ids.Select(id => DashboardLiveHub.Group(oldYear, id)).ToList())
                        .DashboardResubscribe().WaitAsync(ct);
                previousYear = year;
                if (ids.Length == 0) continue;
                if (year is not { } currentYear) continue;

                var clients = hub.Clients.Groups(ids.Select(id => DashboardLiveHub.Group(currentYear, id)).ToList());
                await (IsListening ? clients.DashboardChanged() : clients.DashboardUnavailable()).WaitAsync(ct);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Dashboard invalidation could not be sent ({ErrorType}).", exception.GetType().Name);
                // The browser also re-subscribes and refreshes on its bounded recovery/clock tick.
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
                pending.Writer.TryWrite(true);
            }
        }
    }
}

internal static class DashboardLiveUpdates
{
    internal static IServiceCollection AddDashboardLiveUpdates(this IServiceCollection services)
    {
        services.AddSingleton<DashboardLiveTicket>();
        services.AddSingleton<DashboardChangeListener>();
        services.AddHostedService<DashboardChangeListener>(provider => provider.GetRequiredService<DashboardChangeListener>());
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, DashboardLiveAuthenticationHandler>(DashboardLiveTicket.Scheme, _ => { });
        return services;
    }

    internal static void MapDashboardLiveUpdates(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/dashboard/live-ticket", (
            DashboardTicketRequest input, HttpContext http, DashboardLiveTicket tickets) =>
        {
            if (!DashboardLiveTicket.ValidKey(input.Key) || !tickets.OriginAllowed(http.Request)
                || http.Request.Headers.ContainsKey(Fastasys.ApiService.Security.AccessPreview.Header)
                || !int.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                || !long.TryParse(http.User.FindFirstValue("exp"), NumberStyles.None, CultureInfo.InvariantCulture, out var expiry))
                return Results.Forbid();

            var now = DateTimeOffset.UtcNow;
            var expires = DateTimeOffset.FromUnixTimeSeconds(expiry);
            if (expires <= now) return Results.Forbid();
            if (expires > now.AddMinutes(15)) expires = now.AddMinutes(15);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Cookies.Append(DashboardLiveTicket.CookieName(input.Key), tickets.Issue(userId, input.Key, expires),
                new CookieOptions
                {
                    Path = DashboardLiveTicket.Path,
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Strict,
                    Expires = expires,
                    IsEssential = true
                });
            return Results.NoContent();
        }).RequireAuthorization("CheckInLiveView");

        // The cookie may only clear its own scoped tab credential; no ordinary API capability is granted.
        endpoints.MapPost(DashboardLiveTicket.Path + "/release", (HttpContext http) =>
        {
            var key = http.Request.Query["key"].ToString();
            http.Response.Cookies.Delete(DashboardLiveTicket.CookieName(key), new CookieOptions
            {
                Path = DashboardLiveTicket.Path,
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict
            });
            http.Response.Headers.CacheControl = "no-store";
            return Results.NoContent();
        }).RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = DashboardLiveTicket.Scheme });

        endpoints.MapHub<DashboardLiveHub>(DashboardLiveTicket.Path, options =>
        {
            options.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling;
            options.LongPolling.PollTimeout = TimeSpan.FromSeconds(25);
            options.CloseOnAuthenticationExpiration = true;
        });
    }

    internal sealed record DashboardTicketRequest(string Key);
}
