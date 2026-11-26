using System.Text.RegularExpressions;
using FleetMonitor.Api.Infrastructure.Http;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Modules.Realtime;
using FleetMonitor.Api.Modules.Vehicles;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FleetMonitor.Api.Modules.Admin;

// Admin-only endpoints. A non-admin gets 403 (there is no hidden resource to protect here).
// The check is the Access module's IsAdmin (role from the database), not a role policy.
public static partial class AdminEndpoints
{
    // The code is used in MQTT topics (vehicles/{code}/...), so it must never contain '/', '+' or '#'.
    [GeneratedRegex("^[A-Z0-9-]{3,32}$")]
    private static partial Regex VehicleCodePattern();

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin"); // authenticated (fallback policy)
        admin.MapGet("/users", GetUsers);
        admin.MapPut("/users/{id:guid}/fleets", ReplaceUserFleets);
        admin.MapPost("/vehicles", CreateVehicle);
        return app;
    }

    // Null = allowed. Otherwise the 401/403 result to return.
    private static async Task<IResult?> RequireAdminAsync(HttpContext http, IAccessService accessService, CancellationToken ct)
    {
        var access = await accessService.GetCurrentAsync(http.User, ct);
        if (access is null)
            return TypedResults.Unauthorized();
        return access.IsAdmin ? null : ApiProblems.Forbidden();
    }

    private static async Task<IResult> GetUsers(HttpContext http, IAccessService accessService, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (await RequireAdminAsync(http, accessService, ct) is { } denied)
            return denied;

        return TypedResults.Ok(await QueryUsers(db, clock).ToListAsync(ct));
    }

    private static async Task<IResult> ReplaceUserFleets(
        Guid id,
        ReplaceUserFleetsRequest request,
        HttpContext http,
        IAccessService accessService,
        IUserConnectionRegistry realtimeConnections,
        AppDbContext db,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (await RequireAdminAsync(http, accessService, ct) is { } denied)
            return denied;

        if (request.FleetIds is null)
            return ApiProblems.Invalid("fleetIds", "Required (use an empty list to remove all assignments).");

        if (!await db.Users.AnyAsync(u => u.Id == id, ct))
            return ApiProblems.NotFound();

        var fleetIds = request.FleetIds.Distinct().ToList();
        var known = await db.Fleets.Where(f => fleetIds.Contains(f.Id)).Select(f => f.Id).ToListAsync(ct);
        var unknown = fleetIds.Except(known).ToList();
        if (unknown.Count > 0)
            return ApiProblems.Invalid("fleetIds", $"Unknown fleet id(s): {string.Join(", ", unknown)}.");

        // Replace = delete all + insert, in one transaction. REST requests see it on the next request.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var previous = await db.UserFleets.Where(uf => uf.UserId == id).Select(uf => uf.FleetId).ToListAsync(ct);
        await db.UserFleets.Where(uf => uf.UserId == id).ExecuteDeleteAsync(ct);
        db.UserFleets.AddRange(fleetIds.Select(fleetId => new UserFleet { UserId = id, FleetId = fleetId }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        // Open realtime connections were put in groups for the old fleets. Close them (after the commit,
        // so the reconnect reads the new assignments); the client reconnects and gets the new groups.
        if (!previous.ToHashSet().SetEquals(fleetIds))
            realtimeConnections.AbortConnections(id);

        return TypedResults.Ok(await QueryUsers(db, clock, onlyUserId: id).SingleAsync(ct));
    }

    private static async Task<IResult> CreateVehicle(
        CreateVehicleRequest request, HttpContext http, IAccessService accessService, AppDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (await RequireAdminAsync(http, accessService, ct) is { } denied)
            return denied;

        if (request.Code is null || !VehicleCodePattern().IsMatch(request.Code))
            return ApiProblems.Invalid("code", "3-32 characters: uppercase letters, digits and '-'.");
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 100)
            return ApiProblems.Invalid("name", "Required, at most 100 characters.");
        if (request.FleetId is null || !await db.Fleets.AnyAsync(f => f.Id == request.FleetId, ct))
            return ApiProblems.Invalid("fleetId", "Unknown fleet.");
        if (await db.Vehicles.AnyAsync(v => v.Code == request.Code, ct))
            return DuplicateCode();

        var now = clock.GetUtcNow().UtcDateTime;
        var vehicle = new Vehicle
        {
            Id = Guid.CreateVersion7(),
            Code = request.Code,
            Name = request.Name.Trim(),
            Type = VehicleType.Drone,
            FleetId = request.FleetId.Value,
            CreatedAt = now,
            // Vehicle and its state row are inserted by one SaveChanges, i.e. one transaction.
            State = new VehicleState { Connectivity = Connectivity.Offline, UpdatedAt = now },
        };
        db.Vehicles.Add(vehicle);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return DuplicateCode(); // lost a race with a concurrent request for the same code
        }

        var created = await db.Vehicles.AsNoTracking().Where(v => v.Id == vehicle.Id).SelectRows().SingleAsync(ct);
        return TypedResults.Created($"/api/vehicles/{vehicle.Id}", created.ToFull());
    }

    private static ProblemHttpResult DuplicateCode() =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "A vehicle with this code already exists.");

    // One query: users + role + assigned fleets. Filters must go before the projection
    // (EF cannot translate a Where on the constructed DTO).
    private static IQueryable<AdminUserDto> QueryUsers(AppDbContext db, TimeProvider clock, Guid? onlyUserId = null)
    {
        var now = clock.GetUtcNow();
        var users = db.Users.AsNoTracking();
        if (onlyUserId is not null)
            users = users.Where(u => u.Id == onlyUserId);

        return users
            .OrderBy(u => u.Email)
            .Select(u => new AdminUserDto(
                u.Id,
                u.Email!,
                u.DisplayName,
                db.UserRoles.Where(ur => ur.UserId == u.Id)
                    .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name)
                    .FirstOrDefault(),
                u.Fleets.OrderBy(uf => uf.Fleet!.Name).Select(uf => new FleetRef(uf.FleetId, uf.Fleet!.Name)).ToList(),
                u.LockoutEnd != null && u.LockoutEnd > now));
    }
}
