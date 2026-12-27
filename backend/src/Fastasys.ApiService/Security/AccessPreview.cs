using Fastasys.ApiService.Modules.Outlets.Contracts;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;

namespace Fastasys.ApiService.Security;

public sealed class AccessPreview(IDataProtectionProvider protection)
{
    public const string Header = "X-Fastasys-Access-Preview";
    private readonly ITimeLimitedDataProtector tickets = protection.CreateProtector("Fastasys.AdminAccessPreview.v1")
        .ToTimeLimitedDataProtector();

    public string Start(string bearer, int actor, int target, DateTimeOffset expiresAt) =>
        tickets.Protect(JsonSerializer.Serialize(new Ticket(actor, target, Fingerprint(bearer))), expiresAt);

    internal Ticket? Read(string ticket, string bearer)
    {
        try
        {
            var value = JsonSerializer.Deserialize<Ticket>(tickets.Unprotect(ticket));
            return value?.Credential == Fingerprint(bearer) ? value : null;
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    private static string Fingerprint(string bearer) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(bearer)));

    internal sealed record Ticket(int Actor, int Target, string Credential);

    internal static async Task<UserInfoDto?> LoadTargetAsync(FastasysDbContext db, IOutletMembershipFacts outlets, int id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .Include(value => value.UserRoles).ThenInclude(assignment => assignment.Role)
            .ThenInclude(role => role.RolePrivileges).ThenInclude(grant => grant.Privilege)
            .SingleOrDefaultAsync(value => value.Id == id && value.IsActive, ct);
        if (user is null) return null;
        return new UserInfoDto(
            user.Id, user.Username, user.Email, user.FirstName, user.LastName,
            user.UserRoles.Select(assignment => assignment.Role.Name).Distinct(),
            await EffectivePrivileges.ForUserAsync(outlets, user, ct)
        );
    }

    internal static ClaimsPrincipal Principal(UserInfoDto target)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, target.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, target.Username),
            new(ClaimTypes.Email, target.Email),
            new("FirstName", target.FirstName),
            new("LastName", target.LastName),
        };
        claims.AddRange(target.Roles.Select(role => new Claim(ClaimTypes.Role, role)));
        claims.AddRange(target.Privileges.Select(key => new Claim("privilege", key)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "FastasysAccessPreview"));
    }
}

public sealed class AccessPreviewMiddleware(RequestDelegate next, ILogger<AccessPreviewMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext http, AccessPreview preview, FastasysDbContext db, IOutletMembershipFacts outlets)
    {
        if (!http.Request.Headers.TryGetValue(AccessPreview.Header, out var ticket))
        {
            await next(http);
            return;
        }

        http.Response.Headers.CacheControl = "private, no-store";
        if (!http.Request.Path.StartsWithSegments("/api") || ticket.Count != 1 || ticket[0] is not { Length: > 0 and <= 2000 }
            || !int.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)
            || !http.User.IsInRole(RequireActiveAdminFilter.Role)
            || !await RequireActiveAdminFilter.IsActiveAdminAsync(db, actorId, http.RequestAborted)
            || preview.Read(ticket[0]!, http.Request.Headers.Authorization.ToString()) is not { } grant
            || grant.Actor != actorId)
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (!AccessPreviewReads.Allows(http))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            await http.Response.WriteAsJsonAsync(new { code = "access_preview_read_only" }, http.RequestAborted);
            return;
        }

        var target = await AccessPreview.LoadTargetAsync(db, outlets, grant.Target, http.RequestAborted);
        if (target is null)
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var actor = http.User;
        // Never mix the admin's claims into the principal that normal application policies and row-level
        // access checks see. The original actor is retained for audit only.
        logger.LogInformation("Access preview read: admin {ActorUserId}, target {TargetUserId}, endpoint {Endpoint}",
            actorId, target.Id, http.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>()?.DisplayName);
        var authFeature = http.Features.Get<IAuthenticateResultFeature>();
        var originalAuthenticateResult = authFeature?.AuthenticateResult;
        http.User = AccessPreview.Principal(target);
        if (authFeature is not null)
        {
            authFeature.AuthenticateResult = AuthenticateResult.Success(
                new AuthenticationTicket(http.User, JwtBearerDefaults.AuthenticationScheme)
            );
        }

        try
        {
            await next(http);
        }
        finally
        {
            http.User = actor;
            if (authFeature is not null) authFeature.AuthenticateResult = originalAuthenticateResult;
        }
    }
}
