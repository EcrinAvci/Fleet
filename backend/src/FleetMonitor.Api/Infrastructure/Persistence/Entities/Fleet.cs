namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

public class Fleet
{
    public Guid Id { get; set; }
    public required string Name { get; set; }

    public List<Vehicle> Vehicles { get; set; } = [];
}

// Join table: which users are assigned to which fleets. Admins see all fleets regardless.
public class UserFleet
{
    public Guid UserId { get; set; }
    public Guid FleetId { get; set; }

    public AppUser? User { get; set; }
    public Fleet? Fleet { get; set; }
}
