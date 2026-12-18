using Fastasys.ApiService.Data;
using Fastasys.ApiService.Data.Entities;

namespace Fastasys.ApiService.Security;

public class LoggingPersistenceProvider(FastasysDbContext db) : ILoggerProvider
{
    readonly FastasysDbContext db = db;

    public ILogger CreateLogger(string name)
    {
        return new LoggingPersistenceLogger(db);
    }

    public void Dispose()
    {
        db.SaveChanges();
        GC.SuppressFinalize(this);
    }
}

class LoggingPersistenceLogger(FastasysDbContext db) : ILogger
{
    readonly FastasysDbContext db = db;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => default;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
    )
    {
        Console.WriteLine("LoggingPersistenceLogger.log");
        if (!IsEnabled(logLevel))
        {
            return;
        }
        else
        {
            db.Add(new LogEntry((int)logLevel, formatter(state, exception)));
            db.SaveChanges();
        }
    }
}
