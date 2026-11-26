using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace FleetMonitor.Api.Tests.Infrastructure;

// A real SignalR client connected to the in-memory test server (long polling over the TestServer handler).
// Records everything it receives.
public sealed class HubClient : IAsyncDisposable
{
    private readonly TaskCompletionSource<Exception?> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<JsonElement> _subscribed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HubConnection Connection { get; }
    public ConcurrentQueue<JsonElement> VehicleUpdates { get; } = new();
    public ConcurrentQueue<JsonElement> ConnectivityChanges { get; } = new();

    private HubClient(HubConnection connection)
    {
        Connection = connection;
        connection.On<JsonElement>("Subscribed", s => _subscribed.TrySetResult(s));
        connection.On<JsonElement>("VehicleUpdated", VehicleUpdates.Enqueue);
        connection.On<JsonElement>("ConnectivityChanged", ConnectivityChanges.Enqueue);
        connection.Closed += error =>
        {
            _closed.TrySetResult(error);
            return Task.CompletedTask;
        };
    }

    public static HubClient Create(ApiFactory factory, string accessToken) =>
        new(new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/vehicles"), o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
                o.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
            })
            .Build());

    // WebSockets through the TestServer, like the app: no negotiate request, token in the query string.
    public static HubClient CreateWebSockets(ApiFactory factory, string accessToken) =>
        new(new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/vehicles"), o =>
            {
                o.Transports = HttpTransportType.WebSockets;
                o.SkipNegotiation = true;
                o.WebSocketFactory = async (context, ct) =>
                {
                    var uri = new UriBuilder(context.Uri) { Query = $"access_token={Uri.EscapeDataString(accessToken)}" }.Uri;
                    return await factory.Server.CreateWebSocketClient().ConnectAsync(uri, ct);
                };
            })
            .Build());

    // Connects and waits until the server has put the connection in its groups ("Subscribed").
    public static async Task<HubClient> ConnectAsync(ApiFactory factory, string accessToken)
    {
        var client = Create(factory, accessToken);
        await client.Connection.StartAsync();
        await client.WaitForSubscribedAsync();
        return client;
    }

    public Task<JsonElement> WaitForSubscribedAsync() => _subscribed.Task.WaitAsync(TimeSpan.FromSeconds(10));

    // True if the server closed the connection within the timeout.
    public async Task<bool> WaitForClosedAsync(TimeSpan timeout)
    {
        var finished = await Task.WhenAny(_closed.Task, Task.Delay(timeout));
        return finished == _closed.Task;
    }

    public static async Task<JsonElement> WaitForAsync(ConcurrentQueue<JsonElement> queue, Func<JsonElement, bool> match, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var hit = queue.FirstOrDefault(match);
            if (hit.ValueKind != JsonValueKind.Undefined)
                return hit;
            await Task.Delay(50);
        }
        throw new TimeoutException($"Timed out waiting for {what}");
    }

    public async ValueTask DisposeAsync() => await Connection.DisposeAsync();
}
