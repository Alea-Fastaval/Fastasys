namespace Fastasys.ApiService.Modules.Outlets.Contracts;

public static class OutletPrivileges
{
    public const string View = "sales_outlet_view";
    public const string Edit = "sales_outlet_edit";
}

public record OutletMembershipAccess(bool CanView, bool CanManage);

public interface IOutletMembershipFacts
{
    Task<OutletMembershipAccess> ReadActiveAsync(int userId, CancellationToken ct);
}
