using System.Security.Claims;

namespace Fastasys.ApiService.Modules.Activities.Authorization;

public static class TeamPlacementAccess
{
    public const string Privilege = "team_assignment_edit";
    public const string Policy = "TeamPlacementManagement";

    public static bool CanManage(ClaimsPrincipal? user) =>
        user?.IsInRole("Admin") == true || user?.HasClaim("privilege", Privilege) == true;
}
