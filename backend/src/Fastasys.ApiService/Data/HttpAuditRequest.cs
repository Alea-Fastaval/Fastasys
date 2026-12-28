namespace Fastasys.ApiService.Data;

internal sealed class HttpAuditRequest(IHttpContextAccessor request) : IAuditRequest
{
    public int? Actor => CommittedAudit.Actor(request.HttpContext);
}
