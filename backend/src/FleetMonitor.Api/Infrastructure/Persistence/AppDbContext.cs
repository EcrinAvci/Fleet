using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace FleetMonitor.Api.Infrastructure.Persistence;

// Single DbContext for the whole modular monolith, used directly by the modules (no repositories).
public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Fleet> Fleets => Set<Fleet>();
    public DbSet<UserFleet> UserFleets => Set<UserFleet>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<VehicleState> VehicleStates => Set<VehicleState>();
    public DbSet<Telemetry> Telemetry => Set<Telemetry>();
    public DbSet<VehicleEvent> VehicleEvents => Set<VehicleEvent>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Enums as readable strings in the database (no magic numbers in SQL or in the data).
        configurationBuilder.Properties<VehicleType>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<VehicleStatus>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<Connectivity>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<VehicleEventType>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder); // Identity tables

        // Shorter names for the Identity tables than the default AspNet* ones.
        builder.Entity<AppUser>(e =>
        {
            e.ToTable("users");
            e.Property(u => u.DisplayName).HasMaxLength(100);
        });
        builder.Entity<IdentityRole<Guid>>().ToTable("roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");

        builder.Entity<Fleet>(e =>
        {
            e.ToTable("fleets");
            e.Property(f => f.Name).HasMaxLength(100);
            e.HasIndex(f => f.Name).IsUnique();
        });

        builder.Entity<UserFleet>(e =>
        {
            e.ToTable("user_fleets");
            e.HasKey(uf => new { uf.UserId, uf.FleetId });
            e.HasOne(uf => uf.User).WithMany(u => u.Fleets).HasForeignKey(uf => uf.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(uf => uf.Fleet).WithMany().HasForeignKey(uf => uf.FleetId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Vehicle>(e =>
        {
            e.ToTable("vehicles");
            e.Property(v => v.Code).HasMaxLength(32);
            e.Property(v => v.Name).HasMaxLength(100);
            e.HasIndex(v => v.Code).IsUnique();
            // A fleet that still has vehicles cannot be deleted.
            e.HasOne(v => v.Fleet).WithMany(f => f.Vehicles).HasForeignKey(v => v.FleetId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<VehicleState>(e =>
        {
            e.ToTable("vehicle_states");
            e.HasKey(s => s.VehicleId);
            e.HasOne(s => s.Vehicle).WithOne(v => v.State).HasForeignKey<VehicleState>(s => s.VehicleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(s => s.Extra).HasColumnType("jsonb");
        });

        builder.Entity<Telemetry>(e =>
        {
            e.ToTable("telemetry");
            e.Property(t => t.Extra).HasColumnType("jsonb");
            // Idempotency: QoS 1 may deliver the same message twice.
            e.HasIndex(t => new { t.VehicleId, t.Seq }).IsUnique();
            // Track queries: newest points of one vehicle.
            e.HasIndex(t => new { t.VehicleId, t.RecordedAt }).IsDescending(false, true);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(t => t.VehicleId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<VehicleEvent>(e =>
        {
            e.ToTable("vehicle_events");
            e.Property(ev => ev.FromValue).HasMaxLength(20);
            e.Property(ev => ev.ToValue).HasMaxLength(20);
            e.HasIndex(ev => new { ev.VehicleId, ev.OccurredAt }).IsDescending(false, true);
            e.HasOne<Vehicle>().WithMany().HasForeignKey(ev => ev.VehicleId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<RefreshToken>(e =>
        {
            e.ToTable("refresh_tokens");
            e.Property(t => t.TokenHash).HasMaxLength(64); // SHA-256 as hex
            e.HasIndex(t => t.TokenHash).IsUnique();
            e.HasIndex(t => t.UserId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<RefreshToken>().WithMany().HasForeignKey(t => t.ReplacedById).OnDelete(DeleteBehavior.SetNull);
        });

        // Columns, keys and indexes are snake_case via UseSnakeCaseNamingConvention() in Program.cs,
        // matching the table names above and keeping raw SQL in Ingest readable.
    }
}
