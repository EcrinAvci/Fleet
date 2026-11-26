using FleetMonitor.Api.Infrastructure.Http;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Access;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace FleetMonitor.Api.Modules.Vehicles;

// Read-only REST for fleets, vehicles, track history and events.
// Authorization order for a single vehicle: not visible -> 404 (same as "does not exist"),
// visible but role too low for the feature -> 403. Decisions come from the Access module.
public static class VehiclesEndpoints
{
    public const int MaxTrackPoints = 5_000;
    public static readonly TimeSpan DefaultTrackWindow = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan MaxTrackWindow = TimeSpan.FromHours(24);
    public const int DefaultEventLimit = 50;
    public const int MaxEventLimit = 200;

    public static IEndpointRouteBuilder MapVehiclesEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api"); // authenticated (fallback policy)
        api.MapGet("/fleets", GetFleets);
        api.MapGet("/vehicles", GetVehicles);
        api.MapGet("/vehicles/{id:guid}", GetVehicle);
        api.MapGet("/vehicles/{id:guid}/track", GetTrack);
        api.MapGet("/vehicles/{id:guid}/events", GetEvents);
        return app;
    }

    private static async Task<Results<Ok<IReadOnlyList<FleetRef>>, UnauthorizedHttpResult>> GetFleets(
        HttpContext http, IAccessService accessService, CancellationToken ct)
    {
        var access = await accessService.GetCurrentAsync(http.User, ct);
        if (access is null)
            return TypedResults.Unauthorized();

        return TypedResults.Ok(access.Fleets); // already loaded by the Access module, no extra query
    }

    private static async Task<Results<Ok<List<VehicleSummaryDto>>, Ok<List<VehicleFullDto>>, ValidationProblem, UnauthorizedHttpResult>> GetVehicles(
        Guid? fleetId,
        string? status,
        string? connectivity,
        HttpContext http,
        IAccessService accessService,
        AppDbContext db,
        CancellationToken ct)
    {
        var access = await accessService.GetCurrentAsync(http.User, ct);
        if (access is null)
            return TypedResults.Unauthorized();

        if (!ApiProblems.TryParseEnum<VehicleStatus>(status, out var statusFilter))
            return ApiProblems.Invalid("status", $"Must be one of: {string.Join(", ", Enum.GetNames<VehicleStatus>())}.");
        if (!ApiProblems.TryParseEnum<Connectivity>(connectivity, out var connectivityFilter))
            return ApiProblems.Invalid("connectivity", $"Must be one of: {string.Join(", ", Enum.GetNames<Connectivity>())}.");

        // A fleetId the user cannot see simply matches nothing: same empty result as an unknown fleet.
        var query = db.Vehicles.AsNoTracking().VisibleTo(access);
        if (fleetId is not null)
            query = query.Where(v => v.FleetId == fleetId);
        if (statusFilter is not null)
            query = query.Where(v => v.State!.Status == statusFilter);
        if (connectivityFilter is not null)
            query = query.Where(v => v.State!.Connectivity == connectivityFilter);

        var rows = await query.OrderBy(v => v.Code).SelectRows().ToListAsync(ct); // one SQL query

        return access.CanSeeFullTelemetry
            ? TypedResults.Ok(rows.Select(r => r.ToFull()).ToList())
            : TypedResults.Ok(rows.Select(r => r.ToSummary()).ToList());
    }

    private static async Task<Results<Ok<VehicleSummaryDto>, Ok<VehicleFullDto>, ProblemHttpResult, UnauthorizedHttpResult>> GetVehicle(
        Guid id, HttpContext http, IAccessService accessService, AppDbContext db, CancellationToken ct)
    {
        var access = await accessService.GetCurrentAsync(http.User, ct);
        if (access is null)
            return TypedResults.Unauthorized();

        var row = await db.Vehicles.AsNoTracking().VisibleTo(access).Where(v => v.Id == id).SelectRows().SingleOrDefaultAsync(ct);
        if (row is null)
            return ApiProblems.NotFound();

        return access.CanSeeFullTelemetry ? TypedResults.Ok(row.ToFull()) : TypedResults.Ok(row.ToSummary());
    }

    private static async Task<Results<Ok<TrackDto>, ProblemHttpResult, ValidationProblem, UnauthorizedHttpResult>> GetTrack(
        Guid id,
        DateTimeOffset? from,
        DateTimeOffset? to,
        HttpContext http,
        IAccessService accessService,
        AppDbContext db,
        TimeProvider clock,
        CancellationToken ct)
    {
        var access = await accessService.GetCurrentAsync(http.User, ct);
        if (access is null)
            return TypedResults.Unauthorized();
        if (!await accessService.CanSeeVehicleAsync(access, id, ct))
            return ApiProblems.NotFound();
        if (!access.CanSeeHistory)
            return ApiProblems.Forbidden();

        var toUtc = (to ?? clock.GetUtcNow()).UtcDateTime;
        var fromUtc = from?.UtcDateTime ?? toUtc - DefaultTrackWindow;
        if (fromUtc >= toUtc)
            return ApiProblems.Invalid("from", "'from' must be earlier than 'to'.");
        if (toUtc - fromUtc > MaxTrackWindow)
            return ApiProblems.Invalid("from", "The window between 'from' and 'to' must not exceed 24 hours.");

        // Newest first so that, when truncated, the most recent points are the ones kept.
        // One extra row tells us whether there were more.
        var newestFirst = await db.Telemetry.AsNoTracking()
            .Where(t => t.VehicleId == id && t.RecordedAt >= fromUtc && t.RecordedAt <= toUtc)
            .OrderByDescending(t => t.RecordedAt).ThenByDescending(t => t.Seq)
            .Take(MaxTrackPoints + 1)
            .Select(t => new TrackPointDto(t.RecordedAt, t.Lat, t.Lon, t.AltitudeM, t.SpeedMps, t.HeadingDeg, t.BatteryPct, t.Status))
            .ToListAsync(ct);

        var truncated = newestFirst.Count > MaxTrackPoints;
        var points = newestFirst.Take(MaxTrackPoints).Reverse().ToList(); // ascending for drawing

        return TypedResults.Ok(new TrackDto(id, fromUtc, toUtc, truncated, points));
    }

    private static async Task<Results<Ok<List<VehicleEventDto>>, ProblemHttpResult, ValidationProblem, UnauthorizedHttpResult>> GetEvents(
        Guid id,
        int? limit,
        HttpContext http,
        IAccessService accessService,
        AppDbContext db,
        CancellationToken ct)
    {
        var access = await accessService.GetCurrentAsync(http.User, ct);
        if (access is null)
            return TypedResults.Unauthorized();
        if (!await accessService.CanSeeVehicleAsync(access, id, ct))
            return ApiProblems.NotFound();
        if (!access.CanSeeHistory)
            return ApiProblems.Forbidden();

        var take = limit ?? DefaultEventLimit;
        if (take is < 1 or > MaxEventLimit)
            return ApiProblems.Invalid("limit", $"Must be between 1 and {MaxEventLimit}.");

        var events = await db.VehicleEvents.AsNoTracking()
            .Where(e => e.VehicleId == id)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Take(take)
            .Select(e => new VehicleEventDto(e.Id, e.Type, e.FromValue, e.ToValue, e.OccurredAt, e.ReceivedAt))
            .ToListAsync(ct);

        return TypedResults.Ok(events);
    }
}
