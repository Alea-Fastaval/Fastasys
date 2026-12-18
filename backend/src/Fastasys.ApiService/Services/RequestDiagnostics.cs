using System.Diagnostics;
using System.Threading.Channels;
using Fastasys.ApiService.Controllers;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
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

public sealed class RequestDiagnosticsMiddleware(RequestDelegate next, RequestDiagnostics diagnostics)
{
    public async Task InvokeAsync(HttpContext http)
    {
        var action = http.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (action is null || action.ControllerTypeInfo.AsType() == typeof(LogController))
        {
            await next(http);
            return;
        }

        var started = Stopwatch.GetTimestamp();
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
            // Only static controller/action names and numeric diagnostics. Never persist URLs,
            // headers, request bodies, principals, exception content or arbitrary ILogger output.
            diagnostics.Queue.Writer.TryWrite(
                new LogEntry((int)level, $"{action.ControllerName}.{action.ActionName} · HTTP {status} · {elapsed} ms")
            );
        }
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
                for (var index = 0; index < 64 && reader.TryRead(out var entry); index++)
                    db.LogEntries.Add(entry);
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
