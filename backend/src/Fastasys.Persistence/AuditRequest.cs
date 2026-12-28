namespace Fastasys.ApiService.Data;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AuditChangesAttribute : Attribute;

public interface IAuditRequest
{
    int? Actor { get; }
}
