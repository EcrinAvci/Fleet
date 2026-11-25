using Microsoft.EntityFrameworkCore;

namespace FleetMonitor.Api.Infrastructure.Persistence;

// Single DbContext for the whole modular monolith. Entities and migrations arrive in Phase 1.
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
}
