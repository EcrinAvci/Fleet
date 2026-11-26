using System.Security.Claims;

namespace FleetMonitor.Api.Modules.Access;

public sealed record FleetRef(Guid Id, string Name);

// What one user may see and do, loaded from the database (never from token claims).
public sealed record UserAccess(Guid UserId, string Role, IReadOnlyList<FleetRef> Fleets)
{
    public bool IsAdmin => Role == Roles.Admin;

    // Altitude, speed, heading, extra; track history; status events.
    public bool CanSeeFullTelemetry => Role is Roles.Operator or Roles.Admin;

    public bool CanSeeFleet(Guid fleetId) => IsAdmin || Fleets.Any(f => f.Id == fleetId);
}

// The ONE place that decides who sees what. Other modules ask this service; they never
// read role claims or fleet assignments themselves.
public interface IAccessService
{
    // Null when the user no longer exists or has no role: treat as "no access" (401).
    // Cached for the lifetime of the DI scope, i.e. one HTTP request.
    Task<UserAccess?> GetUserAccessAsync(Guid userId, CancellationToken ct = default);
}

public static class ClaimsPrincipalExtensions
{
    // The JWT "sub" claim (inbound claim mapping is turned off, so it keeps its name).
    public static Guid? GetUserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue("sub"), out var id) ? id : null;
}
