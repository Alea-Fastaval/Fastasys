using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Fastasys.ApiService.Data.Entities;

[Table("audit_entries")]
public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime OccurredAtUtc { get; init; }
    public int ActorUserId { get; init; }

    [MaxLength(32)]
    public required string TargetType { get; init; }

    [MaxLength(64)]
    public required string TargetId { get; init; }

    [MaxLength(16)]
    public required string Action { get; init; }

    public string[]? ChangedFields { get; init; }
}
