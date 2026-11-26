using FleetMonitor.Api.Modules.Access;

namespace FleetMonitor.Api.Modules.Auth;

public sealed record LoginRequest(string? Email, string? Password);

public sealed record RefreshRequest(string? RefreshToken);

public sealed record LogoutRequest(string? RefreshToken);

public sealed record AuthUserDto(Guid Id, string Email, string DisplayName, string Role);

// expiresIn: access token lifetime in seconds.
public sealed record AuthResponse(string AccessToken, string RefreshToken, int ExpiresIn, AuthUserDto User);

public sealed record MeResponse(Guid Id, string Email, string DisplayName, string Role, IReadOnlyList<FleetRef> Fleets);
