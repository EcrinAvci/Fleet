namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

// All enums are stored as strings (see AppDbContext.ConfigureConventions) and serialized as strings in JSON.

public enum VehicleType
{
    Drone,
}

// Reported by the vehicle.
public enum VehicleStatus
{
    Active,
    Idle,
    Charging,
    Fault,
    Maintenance,
}

// Derived by the backend. Kept separate from VehicleStatus everywhere.
public enum Connectivity
{
    Online,
    Offline,
}

public enum VehicleEventType
{
    StatusChanged,
    WentOffline,
    CameOnline,
}
