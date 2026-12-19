using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

[Table("logEntries")]
public class LogEntry(int level, string message)
{
    public int Id { get; set; }
    public int Level { get; set; } = level;
    public string Message { get; set; } = message;
    public DateTime DateTime { get; set; } = DateTime.UtcNow;
    public int? ActorUserId { get; set; }

    public override string ToString()
    {
        return $"LogEntry[Id = {Id}, Level = {Level}, Message = {Message}, time = {DateTime}]";
    }
}
