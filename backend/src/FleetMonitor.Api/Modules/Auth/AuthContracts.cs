using FleetMonitor.Api.Modules.Access;

namespace FleetMonitor.Api.Modules.Auth;

// A record's generated ToString() prints every property. The records below carry a password or a
// token, so they override it: passing one to a logger or into an exception message cannot leak the secret.

public sealed record LoginRequest(string? Email, string? Password)
{
    public override string ToString() => $"LoginRequest {{ Email = {Email}, Password = *** }}";
}

public sealed record RefreshRequest(string? RefreshToken)
{
    public override string ToString() => "RefreshRequest { RefreshToken = *** }";
}

public sealed record LogoutRequest(string? RefreshToken)
{
    public override string ToString() => "LogoutRequest { RefreshToken = *** }";
}

public sealed record AuthUserDto(Guid Id, string Email, string DisplayName, string Role);

// expiresIn: access token lifetime in seconds.
public sealed record AuthResponse(string AccessToken, string RefreshToken, int ExpiresIn, AuthUserDto User)
{
    public override string ToString() =>
        $"AuthResponse {{ AccessToken = ***, RefreshToken = ***, ExpiresIn = {ExpiresIn}, User = {User} }}";
}

public sealed record MeResponse(Guid Id, string Email, string DisplayName, string Role, IReadOnlyList<FleetRef> Fleets);
