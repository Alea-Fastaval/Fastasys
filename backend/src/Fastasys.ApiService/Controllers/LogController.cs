using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Controllers
{
    [Authorize(Policy = "LogView")]
    [Route("api/[controller]")]
    [ApiController]
    public sealed class LogController(FastasysDbContext db) : ControllerBase
    {
        [HttpGet()]
        public async Task<List<LogEntry>> GetLogs(
            [FromQuery] int page,
            [FromQuery] int pageSize,
            [FromQuery] string? filter,
            [FromQuery] int logLevel
        )
        {
            var _filter = filter ??= "";
            return await db
                .LogEntries.Where(logEntry => logEntry.Message.Contains(_filter))
                .Where(logEntry => logEntry.Level >= logLevel)
                .OrderByDescending(LogEntry => LogEntry.Id)
                .Skip(pageSize * (page - 1))
                .Take(pageSize)
                .ToListAsync();
        }

        [HttpGet("/count")]
        public async Task<int> GetLogCount()
        {
            return await db.LogEntries.CountAsync();
        }
    }
}
