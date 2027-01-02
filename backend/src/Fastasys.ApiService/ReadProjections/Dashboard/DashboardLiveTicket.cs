using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Encodings.Web;
using Fastasys.ApiService.Data;
using Fastasys.ApiService.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.ReadProjections.Dashboard;

// A dashboard-only credential, not a staff API authentication cookie. The correlation in the URL
// identifies a tab's distinct cookie, and is not itself sufficient to authenticate.
internal sealed class DashboardLiveTicket(IDataProtectionProvider protection, IConfiguration configuration, IHostEnvironment environment)
{
    internal const string Scheme = "DashboardLive";
    internal const string Path = "/api/live/dashboard";
    private readonly ITimeLimitedDataProtector protector = protection.CreateProtector("Fastasys.DashboardLive.v1").ToTimeLimitedDataProtector();

    internal static bool ValidKey(string? key) => Guid.TryParseExact(key, "N", out _);
    internal static string CookieName(string key) => $"FastasysDashboard-{key}";

    internal bool OriginAllowed(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Origin", out var values))
            return !request.Headers.ContainsKey("Upgrade") && !request.HttpContext.WebSockets.IsWebSocketRequest;
        if (values.Count != 1 || !Uri.TryCreate(values[0], UriKind.Absolute, out var origin)
            || origin.UserInfo.Length != 0 || origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            return false;

        var configured = configuration["DashboardLive:AllowedOrigin"];
        if (Uri.TryCreate(configured, UriKind.Absolute, out var allowed)
            && allowed.Scheme == Uri.UriSchemeHttps
            && string.Equals(origin.GetLeftPart(UriPartial.Authority), allowed.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            return true;

        // Only the isolated local developer frontend may use HTTP.
        return environment.IsDevelopment() && origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback
            && origin.Host.Equals(request.Host.Host, StringComparison.OrdinalIgnoreCase);
    }

    internal string Issue(int user, string key, DateTimeOffset expires) =>
        protector.Protect(JsonSerializer.Serialize(new Ticket(user, key, expires)), expires);

    internal Ticket? Read(string cookie, string key)
    {
        try
        {
            var ticket = JsonSerializer.Deserialize<Ticket>(protector.Unprotect(cookie));
            return ticket is { User: > 0 } && ticket.Key == key ? ticket : null;
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    internal sealed record Ticket(int User, string Key, DateTimeOffset Expires);
}

internal sealed class DashboardLiveAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    DashboardLiveTicket tickets,
    FastasysDbContext db
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Only the hub's explicitly selected scheme can consume this cookie.
        if (!Request.Path.StartsWithSegments(DashboardLiveTicket.Path) || !tickets.OriginAllowed(Request)
            || Request.Headers.ContainsKey(AccessPreview.Header)
            || !Request.Query.TryGetValue("key", out var values) || values.Count != 1
            || values[0] is not { } key || !DashboardLiveTicket.ValidKey(key)
            || !Request.Cookies.TryGetValue(DashboardLiveTicket.CookieName(key), out var cookie)
            || tickets.Read(cookie, key) is not { } ticket
            || !await db.Users.AsNoTracking().AnyAsync(user => user.Id == ticket.User && user.IsActive, Context.RequestAborted))
            return AuthenticateResult.Fail("Dashboard live authentication failed.");

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, ticket.User.ToString(CultureInfo.InvariantCulture))], Scheme.Name));
        return AuthenticateResult.Success(new AuthenticationTicket(principal,
            new AuthenticationProperties { ExpiresUtc = ticket.Expires }, Scheme.Name));
    }
}
