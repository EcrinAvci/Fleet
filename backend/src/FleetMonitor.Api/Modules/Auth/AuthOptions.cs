using System.ComponentModel.DataAnnotations;

namespace FleetMonitor.Api.Modules.Auth;

// Configuration section "Jwt" (env vars: Jwt__SigningKey, Jwt__Issuer, ...).
public sealed class JwtOptions
{
    public const string Section = "Jwt";

    [Required] public string Issuer { get; set; } = "fleetmonitor";
    [Required] public string Audience { get; set; } = "fleetmonitor-app";

    // HMAC-SHA256 key: at least 32 bytes. No default: the API refuses to start without it,
    // and also with the published placeholder from .env.example (anyone could forge tokens with it).
    [Required, MinLength(32)] public string SigningKey { get; set; } = "";

    // Exactly the value in .env.example (a test keeps the two in sync). ./setup.sh replaces it.
    public const string EnvExamplePlaceholder = "change-me-to-a-random-string-of-at-least-32-characters";

    [Range(1, 60)] public int AccessTokenMinutes { get; set; } = 15;
    [Range(1, 90)] public int RefreshTokenDays { get; set; } = 7;
}

// Configuration section "LoginRateLimit".
public sealed class LoginRateLimitOptions
{
    public const string Section = "LoginRateLimit";

    [Range(1, 10_000)] public int PermitLimit { get; set; } = 10;
    [Range(1, 3600)] public int WindowSeconds { get; set; } = 60;
}
