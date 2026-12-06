namespace Fastasys.ApiService.Services;

/// <summary>
/// The public signup client's access to the API, from the "SignupClient" section of the configuration.
/// </summary>
public class SignupClientOptions
{
    public const string Section = "SignupClient";

    // The CORS policy and rate limit the public signup endpoints use
    public const string CorsPolicy = "SignupClient";
    public const string ReadRateLimit = "SignupRead";

    // The origins the signup client is served from, e.g. "https://tilmelding27.fastaval.dk". Infosys allowed every
    // origin (Access-Control-Allow-Origin: *); only these are allowed. None: only the API's own origin, e.g. through the
    // frontend's nginx.
    public string[] AllowedOrigins { get; set; } = [];

    // How many requests one IP address may make to the signup's read endpoints per minute. Behind a proxy this only
    // works when the proxy's network is in ForwardedHeaders:KnownNetworks; otherwise every client shares the proxy's
    // address and the limit.
    public int ReadRequestsPerMinute { get; set; } = 300;
}
