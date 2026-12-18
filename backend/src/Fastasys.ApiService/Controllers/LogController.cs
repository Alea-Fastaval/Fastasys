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
    }
}


/*

I’d tackle it in this order:

Register LoggingPersistenceProvider as a singleton ILoggerProvider before builder.Build().
Don’t inject the scoped FastasysDbContext into it or call SaveChanges() in Log() or Dispose().
Have the provider enqueue selected events without blocking, and let a background worker batch-write them using its own fresh context.
Keep console logs, exclude EF and the log writer from the database sink, and make sure a failed log write doesn’t fail the request.
*/
