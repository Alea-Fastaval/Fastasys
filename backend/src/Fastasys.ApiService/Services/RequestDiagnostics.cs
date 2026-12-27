using System.Diagnostics;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading.Channels;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Services;

public sealed class RequestDiagnostics
{
    internal Channel<LogEntry> Queue { get; } =
        Channel.CreateBounded<LogEntry>(
            new BoundedChannelOptions(1024) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait }
        );
}

public sealed class RequestDiagnosticsMiddleware(
    RequestDelegate next,
    RequestDiagnostics diagnostics,
    IConfiguration config
)
{
    private readonly string staffAudience = config["Jwt:Audience"] ?? "FastasysClients";
    private readonly string staffIssuer = config["Jwt:Issuer"] ?? "Fastasys";

    public async Task InvokeAsync(HttpContext http)
    {
        var action = http.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (action is null || action.ControllerTypeInfo.AsType() == typeof(LogController))
        {
            await next(http);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        if (action.ControllerTypeInfo.AsType() == typeof(ParticipantsController) && action.ActionName == nameof(ParticipantsController.Search))
        {
            http.Response.OnStarting(() =>
            {
                // This runs after authorization and any valid access preview, before the headers are sent.
                // Expose only elapsed milliseconds to the authenticated staff client, never request data.
                if (http.Response.StatusCode < 400
                    && (StaffActor(http) is not null || http.User.Identity is { IsAuthenticated: true, AuthenticationType: "FastasysAccessPreview" })
                    && !http.Response.Headers.ContainsKey("Server-Timing"))
                {
                    var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    http.Response.Headers["Server-Timing"] = "app;dur=" + elapsed.ToString("F2", CultureInfo.InvariantCulture);
                }
                return Task.CompletedTask;
            });
        }
        try
        {
            await next(http);
            if (http.Response.StatusCode >= 400)
                Record(http.Response.StatusCode);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            Record(StatusCodes.Status500InternalServerError);
            throw;
        }

        void Record(int status)
        {
            var elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var level = status >= 500 ? LogLevel.Error : LogLevel.Warning;
            // Only the static operation, numeric diagnostics and a nullable internal staff ID.
            // Never persist URLs, headers, bodies, claims, exception content or arbitrary ILogger output.
            diagnostics.Queue.Writer.TryWrite(
                new LogEntry((int)level, $"{action.ControllerName}.{action.ActionName} · HTTP {status} · {elapsed} ms")
                {
                    ActorUserId = StaffActor(http),
                }
            );
        }
    }

    private int? StaffActor(HttpContext http)
    {
        // Routing/diagnostics wraps authentication and access preview. Preview restores this original
        // authentication result in finally before we record the request, even if the endpoint throws.
        // Match the staff token context rather than treating an arbitrary numeric subject as a user ID.
        var ticket = http.Features.Get<IAuthenticateResultFeature>()?.AuthenticateResult?.Ticket;
        return
            ticket?.AuthenticationScheme == JwtBearerDefaults.AuthenticationScheme
            && ticket.Principal.Identity?.IsAuthenticated == true
            && ticket.Principal.HasClaim(JwtRegisteredClaimNames.Aud, staffAudience)
            && ticket.Principal.HasClaim(JwtRegisteredClaimNames.Iss, staffIssuer)
            && int.TryParse(
                ticket.Principal.FindFirstValue(ClaimTypes.NameIdentifier),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var id
            )
            && id > 0
            ? id
            : null;
    }
}

public sealed class RequestDiagnosticsWriter(
    RequestDiagnostics diagnostics,
    IServiceScopeFactory scopes,
    IConfiguration config,
    ILogger<RequestDiagnosticsWriter> logger
) : BackgroundService
{
    private readonly int retentionDays = Math.Clamp(config.GetValue("SystemLog:RetentionDays", 14), 1, 90);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(WriteAsync(stoppingToken), PruneAsync(stoppingToken));

    private async Task WriteAsync(CancellationToken ct)
    {
        var reader = diagnostics.Queue.Reader;
        while (await reader.WaitToReadAsync(ct))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
                var entries = new List<LogEntry>();
                for (var index = 0; index < 64 && reader.TryRead(out var entry); index++)
                    entries.Add(entry);

                // Do not look up users on the request path, or keep unresolvable subjects in the log.
                var candidates = entries.Select(entry => entry.ActorUserId).OfType<int>().Distinct().ToArray();
                if (candidates.Length > 0)
                {
                    var existing = await db
                        .Users.AsNoTracking()
                        .Where(user => candidates.Contains(user.Id))
                        .Select(user => user.Id)
                        .ToListAsync(ct);
                    var knownActors = existing.ToHashSet();
                    foreach (var entry in entries)
                    {
                        if (entry.ActorUserId is { } actor && !knownActors.Contains(actor))
                            entry.ActorUserId = null;
                    }
                }
                db.LogEntries.AddRange(entries);
                await db.SaveChangesAsync(ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning("Could not save request diagnostics ({ErrorType}).", exception.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    private async Task PruneAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<FastasysDbContext>();
                if (db.Database.IsRelational())
                {
                    var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
                    await db.LogEntries.Where(entry => entry.DateTime < cutoff).ExecuteDeleteAsync(ct);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning("Could not prune request diagnostics ({ErrorType}).", exception.GetType().Name);
            }
        }
    }
}
