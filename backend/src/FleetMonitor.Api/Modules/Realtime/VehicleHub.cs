using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Access;
using Microsoft.AspNetCore.SignalR;

namespace FleetMonitor.Api.Modules.Realtime;

// Group names. Viewers get the summary shape, Operators and Admins the full shape.
public static class VehicleGroups
{
    public static string Summary(Guid fleetId) => $"fleet:{fleetId}:summary";
    public static string Full(Guid fleetId) => $"fleet:{fleetId}:full";
    public static string For(Guid fleetId, bool full) => full ? Full(fleetId) : Summary(fleetId);
}

// Server -> client messages.
public static class HubMessages
{
    public const string Subscribed = "Subscribed";                   // SubscribedDto, once per connection
    public const string VehicleUpdated = "VehicleUpdated";           // VehicleSummaryDto or VehicleFullDto
    public const string ConnectivityChanged = "ConnectivityChanged"; // ConnectivityChangedDto
}

public sealed record ConnectivityChangedDto(Guid VehicleId, Connectivity Connectivity, DateTime? LastSeenAt, long Version);

// Sent after the connection has joined its groups: which fleets and which payload shape it will receive.
public sealed record SubscribedDto(IReadOnlyList<FleetRef> Fleets, string Shape);

// /hubs/vehicles. Authenticated by the fallback policy (token in the access_token query string).
// The server decides the groups from the Access module; there are deliberately no client-callable
// methods, so a client cannot subscribe itself to anything.
public sealed class VehicleHub(IAccessService accessService, UserConnectionRegistry registry, ILogger<VehicleHub> logger) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.GetUserId() is not { } userId)
        {
            Context.Abort();
            return;
        }

        // Register BEFORE reading the access: an admin change committed after this point aborts us,
        // and one committed before it is already visible in the access we read below.
        registry.Add(userId, Context);

        var access = await accessService.GetUserAccessAsync(userId, Context.ConnectionAborted);
        if (access is null)
        {
            logger.LogInformation("Rejecting realtime connection of user {UserId}: no access", userId);
            Context.Abort();
            return;
        }

        foreach (var fleet in access.Fleets)
            await Groups.AddToGroupAsync(Context.ConnectionId, VehicleGroups.For(fleet.Id, access.CanSeeFullTelemetry), Context.ConnectionAborted);

        await Clients.Caller.SendAsync(
            HubMessages.Subscribed,
            new SubscribedDto(access.Fleets, access.CanSeeFullTelemetry ? "full" : "summary"),
            Context.ConnectionAborted);
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User?.GetUserId() is { } userId)
            registry.Remove(userId, Context.ConnectionId);
        return Task.CompletedTask;
    }
}
