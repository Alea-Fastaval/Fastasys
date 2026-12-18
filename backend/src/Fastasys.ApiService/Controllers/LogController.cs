using System.ComponentModel.DataAnnotations;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

[Route("api/log")]
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LogController(FastasysDbContext db) : ControllerBase
{
    [HttpGet]
    [Authorize(Policy = "LogView")]
    public async Task<LogPage<LogEntry>> GetLogs(
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25,
        [FromQuery, StringLength(100)] string? filter = null,
        [FromQuery, Range(0, 5)] int logLevel = 3,
        CancellationToken ct = default
    )
    {
        var query = db.LogEntries.AsNoTracking().Where(entry => entry.Level >= logLevel);
        if (!string.IsNullOrWhiteSpace(filter))
        {
            var term = filter.Trim().ToUpperInvariant();
            query = query.Where(entry => entry.Message.ToUpper().Contains(term));
        }
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(entry => entry.Id)
            .Skip(pageSize * (page - 1))
            .Take(pageSize)
            .ToListAsync(ct);
        return new(items, total);
    }

    [HttpGet("audit")]
    [Authorize(Policy = "AuditLogView")]
    public async Task<LogPage<AuditLogRow>> GetAudit(
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25,
        [FromQuery, Range(1, int.MaxValue)] int? actor = null,
        [FromQuery, StringLength(64)] string? target = null,
        [FromQuery, StringLength(32)] string? action = null,
        CancellationToken ct = default
    )
    {
        var query = db.AuditEntries.AsNoTracking();
        if (actor.HasValue)
            query = query.Where(entry => entry.ActorUserId == actor.Value);
        if (!string.IsNullOrWhiteSpace(action))
            query = query.Where(entry => entry.Action == action.Trim());
        if (!string.IsNullOrWhiteSpace(target))
        {
            var id = target.Trim();
            var prefix = id + "/";
            query = query.Where(entry =>
                entry.TargetId == id
                || (entry.TargetType == CommittedAudit.LodgingAssignmentType && entry.TargetId.StartsWith(prefix))
            );
        }
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(entry => entry.OccurredAtUtc)
            .ThenByDescending(entry => entry.Id)
            .Skip(pageSize * (page - 1))
            .Take(pageSize)
            .Select(entry => new AuditLogRow(
                entry.Id,
                entry.OccurredAtUtc,
                entry.ActorUserId,
                db.Users.Where(user => user.Id == entry.ActorUserId).Select(user => user.Username).FirstOrDefault(),
                entry.TargetType,
                entry.TargetId,
                entry.Action
            ))
            .ToListAsync(ct);
        return new(items, total);
    }
}

public sealed record LogPage<T>(IReadOnlyList<T> Items, int Total);

public sealed record AuditLogRow(
    long Id,
    DateTime OccurredAtUtc,
    int ActorUserId,
    string? ActorName,
    string TargetType,
    string TargetId,
    string Action
);
