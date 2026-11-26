using FleetMonitor.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FleetMonitor.Api.Modules.Access;

// Registered as scoped: one instance per request, so the lookup cache lives exactly one request.
// Fleet assignments are therefore re-read on every request and a removed assignment applies immediately.
public sealed class AccessService(AppDbContext db) : IAccessService
{
    private readonly Dictionary<Guid, UserAccess?> _cache = [];

    public async Task<UserAccess?> GetUserAccessAsync(Guid userId, CancellationToken ct = default)
    {
        if (_cache.TryGetValue(userId, out var cached))
            return cached;

        var access = await LoadAsync(userId, ct);
        _cache[userId] = access;
        return access;
    }

    public Task<bool> CanSeeVehicleAsync(UserAccess access, Guid vehicleId, CancellationToken ct = default) =>
        db.Vehicles.VisibleTo(access).AnyAsync(v => v.Id == vehicleId, ct);

    private async Task<UserAccess?> LoadAsync(Guid userId, CancellationToken ct)
    {
        var role = await (
                from userRole in db.UserRoles
                join r in db.Roles on userRole.RoleId equals r.Id
                where userRole.UserId == userId
                select r.Name)
            .FirstOrDefaultAsync(ct);

        if (role is null || !Roles.All.Contains(role))
            return null; // unknown user, or a user without a valid role

        var fleets = role == Roles.Admin
            ? db.Fleets // Admin sees all fleets regardless of assignment
            : db.Fleets.Where(f => db.UserFleets.Any(uf => uf.UserId == userId && uf.FleetId == f.Id));

        var visibleFleets = await fleets
            .OrderBy(f => f.Name)
            .Select(f => new FleetRef(f.Id, f.Name))
            .ToListAsync(ct);

        return new UserAccess(userId, role, visibleFleets);
    }
}
