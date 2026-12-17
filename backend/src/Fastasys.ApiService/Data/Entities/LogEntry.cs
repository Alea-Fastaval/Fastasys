using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

[Table("logEntries")]
public class LogEntry
{
    public int Id { get; set; }
    public int Level { get; set; }
    public string Message { get; set; } = string.Empty;

    public LogEntry(int level, string message)
    {
        Level = level;
        Message = message;
    }
}
