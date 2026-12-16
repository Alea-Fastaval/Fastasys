using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Fastasys.Tests;

// Unit tests that call the controllers without MVC opt in to the team scheduling identity.
internal static class TeamPlacementTestContext
{
    internal static ControllerContext Create() =>
        new()
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("privilege", "team_assignment_edit")])),
            },
        };
}
