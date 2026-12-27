using System.Security.Claims;

namespace Fastasys.ApiService.Modules.Lodging.Contracts;

// Use the effective principal so an admin preview never exposes the real admin's lodging privileges.
public static class LodgingAccess
{
    public static bool MayEdit(ClaimsPrincipal? user) =>
        user?.IsInRole("Admin") == true || user?.HasClaim("privilege", "lodging_edit") == true;

    public static bool MayView(ClaimsPrincipal? user) =>
        MayEdit(user) || user?.HasClaim("privilege", "lodging_view") == true;
}
