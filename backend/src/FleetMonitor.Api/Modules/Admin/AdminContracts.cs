using FleetMonitor.Api.Modules.Access;

namespace FleetMonitor.Api.Modules.Admin;

// Fleets = assigned fleets (an Admin sees all fleets regardless, but may have none assigned).
public sealed record AdminUserDto(Guid Id, string Email, string DisplayName, string? Role, IReadOnlyList<FleetRef> Fleets, bool LockedOut);

public sealed record ReplaceUserFleetsRequest(List<Guid>? FleetIds);

public sealed record CreateVehicleRequest(string? Code, string? Name, Guid? FleetId);
