using System.Security.Claims;

namespace Fastasys.ApiService.Controllers;

internal static class AccountingAccess
{
    public static bool CanView(ClaimsPrincipal user) =>
        user.IsInRole("Admin") || user.HasClaim("privilege", "accounting_view") || user.HasClaim("privilege", "accounting_edit");
}
