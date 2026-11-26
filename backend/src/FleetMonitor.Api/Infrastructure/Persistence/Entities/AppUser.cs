using Microsoft.AspNetCore.Identity;

namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

// Identity user. The role (exactly one per user) is stored through Identity roles.
public class AppUser : IdentityUser<Guid>
{
    public required string DisplayName { get; set; }

    public List<UserFleet> Fleets { get; set; } = [];
}
