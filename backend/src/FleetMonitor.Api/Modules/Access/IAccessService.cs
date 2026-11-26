using System.Security.Claims;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;

namespace FleetMonitor.Api.Modules.Access;

public sealed record FleetRef(Guid Id, string Name);

// What one user may see and do, loaded from the database (never from token claims).
public sealed record UserAccess(Guid UserId, string Role, IReadOnlyList<FleetRef> Fleets)
{
    public bool IsAdmin => Role == Roles.Admin;

    // Altitude, speed, heading, extra.
    public bool CanSeeFullTelemetry => Role is Roles.Operator or Roles.Admin;

    // Track history and status events.
    public bool CanSeeHistory => Role is Roles.Operator or Roles.Admin;

    // Visible fleets (for an Admin: all fleets).
    public Guid[] FleetIds { get; } = Fleets.Select(f => f.Id).ToArray();

    public bool CanSeeFleet(Guid fleetId) => IsAdmin || FleetIds.Contains(fleetId);
}

// The ONE place that decides who sees what. Other modules ask this service; they never
// read role claims or fleet assignments themselves.
public interface IAccessService
{
    // Null when the user no longer exists or has no role: treat as "no access" (401).
    // Cached for the lifetime of the DI scope, i.e. one HTTP request.
    Task<UserAccess?> GetUserAccessAsync(Guid userId, CancellationToken ct = default);

    // False both when the vehicle does not exist and when it is in a fleet the user cannot see,
    // so callers return the same 404 for both.
    Task<bool> CanSeeVehicleAsync(UserAccess access, Guid vehicleId, CancellationToken ct = default);
}

public static class AccessExtensions
{
    // The JWT "sub" claim (inbound claim mapping is turned off, so it keeps its name).
    public static Guid? GetUserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue("sub"), out var id) ? id : null;

    public static async Task<UserAccess?> GetCurrentAsync(this IAccessService access, ClaimsPrincipal principal, CancellationToken ct = default) =>
        principal.GetUserId() is { } userId ? await access.GetUserAccessAsync(userId, ct) : null;

    // Restricts a vehicle query to the vehicles the user may see. Every vehicle query goes through this.
    public static IQueryable<Vehicle> VisibleTo(this IQueryable<Vehicle> vehicles, UserAccess access)
    {
        if (access.IsAdmin)
            return vehicles;

        var fleetIds = access.FleetIds;
        return vehicles.Where(v => fleetIds.Contains(v.FleetId));
    }
}
