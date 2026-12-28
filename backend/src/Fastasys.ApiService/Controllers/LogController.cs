using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using Fastasys.ApiService.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers;

[Route("api/log")]
[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class LogController(FastasysDbContext db) : ControllerBase
{
    private const string OperationPattern = @"^[A-Za-z0-9_]{1,64}\.[A-Za-z0-9_]{1,64}$";
    private const string StatusMarker = " · HTTP ";

    [HttpGet("operations")]
    [Authorize(Policy = "LogView")]
    public string[] GetOperations([FromServices] EndpointDataSource endpoints) =>
        endpoints
            .Endpoints.Select(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>())
            .OfType<ControllerActionDescriptor>()
            .Where(action => action.ControllerTypeInfo.AsType() != typeof(LogController))
            .Select(action => $"{action.ControllerName}.{action.ActionName}")
            .Where(operation => Regex.IsMatch(operation, OperationPattern))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

    [HttpGet]
    [Authorize(Policy = "LogView")]
    public async Task<LogPage<DiagnosticLogRow>> GetLogs(
        [FromQuery, Range(1, 1_000_000)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 25,
        [FromQuery, StringLength(100)] string? filter = null,
        [FromQuery, Range(0, 5)] int logLevel = 3,
        [FromQuery] string[]? matchingEndpoints = null,
        [FromQuery] string[]? matchingStatuses = null,
        [FromQuery, StringLength(100)] string? actor = null,
        [FromQuery, RegularExpression(OperationPattern)] string? operation = null,
        CancellationToken ct = default
    )
    {
        var query = db.LogEntries.AsNoTracking().Where(entry => entry.Level >= logLevel);
        if (!string.IsNullOrEmpty(operation))
        {
            var prefix = operation + StatusMarker;
            query = query.Where(entry => entry.Message.StartsWith(prefix));
        }
        if (!string.IsNullOrWhiteSpace(filter))
        {
            var term = filter.Trim().ToUpperInvariant();
            var endpoints = (matchingEndpoints ?? []).Take(64).ToArray();
            var codes = (matchingStatuses ?? []).Take(32).ToArray();
            query = query.Where(entry =>
                entry.Message.ToUpper().Contains(term)
                || (
                    entry.Message.Contains(StatusMarker)
                    && (
                        endpoints.Contains(entry.Message.Substring(0, Math.Max(0, entry.Message.IndexOf(" · "))))
                        || codes.Contains(
                            entry.Message.Substring(entry.Message.IndexOf(StatusMarker) + StatusMarker.Length, 3)
                        )
                    )
                )
            );
        }
        var rows = query.Select(entry => new
        {
            entry.Id,
            entry.Level,
            entry.Message,
            entry.DateTime,
            entry.ActorUserId,
            ActorName = db
                .Users.Where(user => user.Id == entry.ActorUserId)
                .Select(user => user.Username)
                .FirstOrDefault(),
        });
        if (!string.IsNullOrWhiteSpace(actor))
        {
            var term = actor.Trim().ToUpperInvariant();
            int? actorId = int.TryParse(
                term.TrimStart('#'),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var id
            )
                ? id
                : null;
            rows = rows.Where(row =>
                (actorId != null && row.ActorUserId == actorId)
                || (row.ActorName != null && row.ActorName.ToUpper().Contains(term))
            );
        }

        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(row => row.Id)
            .Skip(pageSize * (page - 1))
            .Take(pageSize)
            .Select(row => new DiagnosticLogRow(
                row.Id,
                row.Level,
                row.Message,
                row.DateTime,
                row.ActorUserId,
                row.ActorName
            ))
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
        [FromQuery, StringLength(100)] string? search = null,
        [FromQuery] string[]? matchingActions = null,
        [FromQuery] string[]? matchingTargets = null,
        [FromQuery, StringLength(64)] string? labeledTargetId = null,
        [FromQuery, StringLength(64)] string? timeZone = null,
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
        var rows = query.Select(entry => new
        {
            entry.Id,
            entry.OccurredAtUtc,
            entry.ActorUserId,
            ActorName = db
                .Users.Where(user => user.Id == entry.ActorUserId)
                .Select(user => user.Username)
                .FirstOrDefault(),
            ActorFullName = db
                .Users.Where(user => user.Id == entry.ActorUserId)
                .Select(user => (user.FirstName + " " + user.LastName).Trim())
                .FirstOrDefault(),
            entry.TargetType,
            entry.TargetId,
            entry.Action,
            entry.ChangedFields,
        });
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToUpperInvariant();
            var idTerm = term.TrimStart('#');
            var actions = (matchingActions ?? []).Take(24).ToArray();
            var targets = (matchingTargets ?? []).Take(32).ToArray();
            var targetId = labeledTargetId?.ToUpperInvariant();
            var targetPrefix = targetId + "/";
            var (start, end) = SearchTimestamp(search.Trim(), timeZone);

            rows = rows.Where(row =>
                (row.ActorName != null && row.ActorName.ToUpper().Contains(term))
                || (row.ActorFullName != null && row.ActorFullName.ToUpper().Contains(term))
                || (
                    row.ActorFullName != null
                    && row.ActorName != null
                    && (row.ActorFullName + " (" + row.ActorName + ")").ToUpper().Contains(term)
                )
                || (
                    idTerm != ""
                    && (row.ActorUserId.ToString().Contains(idTerm) || row.TargetId.ToUpper().Contains(idTerm))
                )
                || actions.Contains(row.Action)
                || (
                    targets.Contains(row.TargetType)
                    && (
                        targetId == null
                        || row.TargetId.ToUpper() == targetId
                        || (
                            row.TargetType == CommittedAudit.LodgingAssignmentType
                            && row.TargetId.ToUpper().StartsWith(targetPrefix)
                        )
                    )
                )
                || (row.OccurredAtUtc >= start && row.OccurredAtUtc < end)
            );
        }

        var total = await rows.CountAsync(ct);
        var items = await rows.OrderByDescending(row => row.OccurredAtUtc)
            .ThenByDescending(row => row.Id)
            .Skip(pageSize * (page - 1))
            .Take(pageSize)
            .Select(row => new AuditLogRow(
                row.Id,
                row.OccurredAtUtc,
                row.ActorUserId,
                row.ActorName,
                row.ActorFullName,
                row.TargetType,
                row.TargetId,
                row.Action,
                row.ChangedFields
            ))
            .ToListAsync(ct);
        return new(items, total);
    }

    private static (DateTime Start, DateTime End) SearchTimestamp(string value, string? timeZone)
    {
        foreach (
            var (formats, period) in new (string[], TimeSpan)[]
            {
                (["d/M/yyyy HH:mm:ss", "d-M-yyyy HH:mm:ss", "yyyy-MM-dd HH:mm:ss"], TimeSpan.FromSeconds(1)),
                (["d/M/yyyy HH:mm", "d-M-yyyy HH:mm", "yyyy-MM-dd HH:mm"], TimeSpan.FromMinutes(1)),
                (["d/M/yyyy", "d-M-yyyy", "yyyy-MM-dd"], TimeSpan.FromDays(1)),
            }
        )
        {
            if (
                !DateTime.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
                || from.Year is 1 or 9999
            )
                continue;
            try
            {
                var zone = timeZone == null ? TimeZoneInfo.Utc : TimeZoneInfo.FindSystemTimeZoneById(timeZone);
                return (TimeZoneInfo.ConvertTimeToUtc(from, zone), TimeZoneInfo.ConvertTimeToUtc(from + period, zone));
            }
            catch (Exception exception)
                when (exception is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
            {
                break;
            }
        }
        var impossible = DateTime.UnixEpoch;
        return (impossible, impossible);
    }
}

public sealed record LogPage<T>(IReadOnlyList<T> Items, int Total);

public sealed record DiagnosticLogRow(
    int Id,
    int Level,
    string Message,
    DateTime DateTime,
    int? ActorUserId,
    string? ActorName
);

public sealed record AuditLogRow(
    long Id,
    DateTime OccurredAtUtc,
    int ActorUserId,
    string? ActorName,
    string? ActorFullName,
    string TargetType,
    string TargetId,
    string Action,
    string[]? ChangedFields
);
