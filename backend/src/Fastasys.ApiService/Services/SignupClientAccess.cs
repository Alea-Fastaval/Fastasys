using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Fastasys.ApiService.Services;

/// <summary>
/// How the public signup client reaches the API: CORS for its origins, a request limit per IP address, and the client's
/// address from the proxy in front of the API. All are read from the configuration when the first request needs them.
/// </summary>
public static class SignupClientAccess
{
    // ForwardedHeaders:KnownNetworks: the networks of the proxies whose X-Forwarded-For is trusted, e.g. "172.16.0.0/12".
    // The API's own machine (loopback) is always trusted. Without the proxy's network every client gets the proxy's
    // address, so they all share one request limit.
    public const string KnownNetworksKey = "ForwardedHeaders:KnownNetworks";

    public static IServiceCollection AddSignupClientAccess(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services.Configure<SignupClientOptions>(configuration.GetSection(SignupClientOptions.Section));
        services.AddSingleton<SignupPasswordGuard>();
        services.AddDataProtection();
        services.AddSingleton<SignupQuoteAccess>();

        services.AddCors();
        services
            .AddOptions<CorsOptions>()
            .Configure<IOptions<SignupClientOptions>>(
                (cors, signup) =>
                    cors.AddPolicy(SignupClientOptions.CorsPolicy, policy =>
                        policy
                            .WithOrigins(signup.Value.AllowedOrigins)
                            .WithMethods(HttpMethods.Get, HttpMethods.Post)
                            .WithHeaders("Content-Type")
                    )
            );

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(SignupClientOptions.ReadRateLimit, context =>
                PerMinute(context, signup => signup.ReadRequestsPerMinute)
            );
            options.AddPolicy(SignupClientOptions.SubmitRateLimit, context =>
                PerMinute(context, signup => signup.SubmitRequestsPerMinute)
            );
            options.AddPolicy(SignupClientOptions.RecoveryRateLimit, context => PerMinute(context, _ => 5));
            options.AddPolicy(SignupClientOptions.RecoveryRedeemRateLimit, context => PerMinute(context, _ => 10));
            options.AddPolicy(SignupClientOptions.QuoteRateLimit, context =>
                PerMinute(context, signup => signup.QuoteRequestsPerMinute)
            );
        });

        services
            .AddOptions<ForwardedHeadersOptions>()
            .Configure<IConfiguration>(
                (options, config) =>
                    ConfigureForwardedHeaders(options, config.GetSection(KnownNetworksKey).Get<string[]>() ?? [])
            );

        return services;
    }

    // The client's address and scheme from the proxy, trusted only from the known networks. Only the last proxy's entry
    // is used (ForwardLimit 1), so a client can't choose its address by sending its own X-Forwarded-For.
    public static void ConfigureForwardedHeaders(ForwardedHeadersOptions options, IEnumerable<string> knownNetworks)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        foreach (var network in knownNetworks)
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        }
    }

    // The request limit is per IP address
    public static string PartitionKey(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // A fixed window of one minute per IP address, with the limit read from the configuration per request. Each policy
    // counts on its own.
    private static RateLimitPartition<string> PerMinute(HttpContext context, Func<SignupClientOptions, int> limitOf)
    {
        var limit = limitOf(context.RequestServices.GetRequiredService<IOptions<SignupClientOptions>>().Value);
        return RateLimitPartition.GetFixedWindowLimiter(PartitionKey(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        });
    }
}
