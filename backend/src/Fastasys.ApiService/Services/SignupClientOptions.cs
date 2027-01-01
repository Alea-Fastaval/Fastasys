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
    public const string SubmitRateLimit = "SignupSubmit";
    public const string QuoteRateLimit = "SignupQuote";
    public const string RecoveryRateLimit = "SignupCodeRecovery";
    public const string RecoveryRedeemRateLimit = "SignupCodeRecoveryRedeem";

    // The origins the signup client is served from, e.g. "https://tilmelding27.fastaval.dk". The previous system allowed every
    // origin (Access-Control-Allow-Origin: *); only these are allowed. None: only the API's own origin, e.g. through the
    // frontend's nginx.
    public string[] AllowedOrigins { get; set; } = [];

    // How many requests one IP address may make to the signup's read endpoints per minute. Behind a proxy this only
    // works when the proxy's network is in ForwardedHeaders:KnownNetworks; otherwise every client shares the proxy's
    // address and the limit.
    public int ReadRequestsPerMinute { get; set; } = 300;

    // How many signups one IP address may send to api/signup/submit per minute. Each submit without errors stores a
    // row, so this is much lower than the read limit; the previous system had no limit.
    public int SubmitRequestsPerMinute { get; set; } = 30;

    // Separate budget for debounced, read-only estimates; quotes do not consume the submit or confirm budget.
    public int QuoteRequestsPerMinute { get; set; } = 60;

    // How many wrong participant passwords one IP address may send per hour (SignupPasswordGuard); then it can't try
    // any until the hour is over. Each participant is also locked for 15 minutes after 10 wrong tries in a row.
    public int WrongPasswordsPerHour { get; set; } = 20;
}
