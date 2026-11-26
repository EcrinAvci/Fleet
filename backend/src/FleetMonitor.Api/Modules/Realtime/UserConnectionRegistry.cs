using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace FleetMonitor.Api.Modules.Realtime;

// Used by other modules (Admin) to make an access change take effect on open connections.
public interface IUserConnectionRegistry
{
    // Closes every open hub connection of the user. The client reconnects, and OnConnectedAsync puts
    // the new connection in the groups that match the user's current access.
    void AbortConnections(Guid userId);

    int CountConnections(Guid userId);
}

// Open hub connections per user, maintained by VehicleHub. In memory: fine for the single API instance
// this system runs (a scale-out would need a backplane for this and for the groups).
public sealed class UserConnectionRegistry(ILogger<UserConnectionRegistry> logger) : IUserConnectionRegistry
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, HubCallerContext>> _byUser = new();

    public void Add(Guid userId, HubCallerContext connection) =>
        _byUser.GetOrAdd(userId, _ => new()).TryAdd(connection.ConnectionId, connection);

    public void Remove(Guid userId, string connectionId)
    {
        if (_byUser.TryGetValue(userId, out var connections))
            connections.TryRemove(connectionId, out _);
    }

    public void AbortConnections(Guid userId)
    {
        if (!_byUser.TryGetValue(userId, out var connections))
            return;

        foreach (var connection in connections.Values)
            connection.Abort(); // OnDisconnectedAsync removes it from the registry

        if (!connections.IsEmpty)
            logger.LogInformation("Closed {Count} realtime connection(s) of user {UserId} after an access change", connections.Count, userId);
    }

    public int CountConnections(Guid userId) => _byUser.TryGetValue(userId, out var c) ? c.Count : 0;
}
