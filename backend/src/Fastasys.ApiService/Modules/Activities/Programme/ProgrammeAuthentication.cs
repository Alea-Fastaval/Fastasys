using System.Security.Claims;
using System.Threading.RateLimiting;
using Fastasys.ApiService.Services;
using Fastasys.ApiService.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;

namespace Fastasys.ApiService.Modules.Activities.Programme;

internal static class ProgrammeAuthentication
{
    internal const string Scheme = "ProgrammeKeycloak";
    internal const string Policy = "ProgrammeRead";
    internal const string ReadRateLimit = "ProgrammeReadRate";
    internal const string PublishPrivilege = "programme_publish";

    internal static AuthenticationBuilder AddProgrammeAuthentication(this AuthenticationBuilder authentication, IConfiguration configuration)
    {
        var section = configuration.GetSection("ProgrammeAuthentication");
        var enabled = section.GetValue<bool>("Enabled");
        var issuer = section["Issuer"];
        var audience = section["Audience"];
        var client = section["ClientId"];
        var subject = section["ServiceAccountSubject"];
        if (enabled && (!Uri.TryCreate(issuer, UriKind.Absolute, out var authority) || authority.Scheme != Uri.UriSchemeHttps
            || !string.IsNullOrEmpty(authority.UserInfo) || !string.IsNullOrEmpty(authority.Query) || !string.IsNullOrEmpty(authority.Fragment)
            || string.IsNullOrWhiteSpace(audience) || string.IsNullOrWhiteSpace(client) || string.IsNullOrWhiteSpace(subject)))
            throw new InvalidOperationException("ProgrammeAuthentication requires an HTTPS issuer, audience, dedicated client ID and service account subject.");

        authentication.Services.AddRateLimiter(options => options.AddPolicy(ReadRateLimit, context =>
            RateLimitPartition.GetFixedWindowLimiter(SignupClientAccess.PartitionKey(context), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 120,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            })));

        return authentication.AddJwtBearer(Scheme, options =>
        {
            options.MapInboundClaims = false;
            options.SaveToken = false;
            options.IncludeErrorDetails = false;
            options.RequireHttpsMetadata = true;
            if (enabled) options.Authority = issuer;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                IgnoreTrailingSlashWhenValidatingAudience = false,
                ValidateIssuerSigningKey = true,
                RequireSignedTokens = true,
                ValidateLifetime = true,
                RequireExpirationTime = true,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ClockSkew = TimeSpan.Zero
            };
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if (!enabled) context.NoResult();
                    return Task.CompletedTask;
                },
                OnTokenValidated = context =>
                {
                    // A dedicated service account and short token lifetime, not a staff/user JWT.
                    var principal = context.Principal!;
                    if (principal.FindFirst("iss")?.Value != issuer || principal.FindFirst("azp")?.Value != client || principal.FindFirst("sub")?.Value != subject
                        || principal.FindFirst("typ")?.Value != "Bearer"
                        || !long.TryParse(principal.FindFirst("iat")?.Value, out var issued)
                        || !long.TryParse(principal.FindFirst("exp")?.Value, out var expires)
                        || expires <= issued || expires - (decimal)issued > 300
                        || issued > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                        context.Fail("Invalid programme service token.");
                    return Task.CompletedTask;
                }
            };
        });
    }

    internal static Task<bool> CanPublishAsync(FastasysDbContext db, ClaimsPrincipal? user, CancellationToken ct) =>
        int.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? db.Users.AsNoTracking().Where(u => u.Id == id && u.IsActive)
                .SelectMany(u => u.UserRoles).SelectMany(r => r.Role.RolePrivileges)
                .AnyAsync(g => g.Privilege.Key == PublishPrivilege, ct)
            : Task.FromResult(false);

    internal static bool HasReadScope(ClaimsPrincipal principal) =>
        principal.FindAll("scope").SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains("programme:read", StringComparer.Ordinal);
}
