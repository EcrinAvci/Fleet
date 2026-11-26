using System.Text;
using System.Text.Json;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace FleetMonitor.Simulator;

// One MQTT client per drone, each with its own Last Will, like real vehicles.
public sealed class DroneConnection(string code, SimulatorOptions options) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly IMqttClient _client = new MqttClientFactory().CreateMqttClient();
    private readonly string _telemetryTopic = $"vehicles/{code}/telemetry";
    private readonly string _connectionTopic = $"vehicles/{code}/connection";
    private DateTime _nextConnectAttempt = DateTime.MinValue;

    public bool IsConnected => _client.IsConnected;

    public async Task EnsureConnectedAsync(DateTime now, CancellationToken ct)
    {
        if (_client.IsConnected || now < _nextConnectAttempt)
            return;

        var clientOptions = new MqttClientOptionsBuilder()
            .WithTcpServer(options.Host, options.Port)
            .WithCredentials(options.Username, options.Password)
            .WithClientId($"sim-{code}")
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .WithCleanStart(true)
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(10))
            // The broker publishes this if the drone disappears without a clean disconnect.
            .WithWillTopic(_connectionTopic)
            .WithWillPayload("""{"state":"offline"}"""u8.ToArray())
            .WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build();

        try
        {
            await _client.ConnectAsync(clientOptions, ct);
            await PublishAsync(_connectionTopic, """{"state":"online"}"""u8.ToArray(), ct);
            Log.Info($"{code} connected");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _nextConnectAttempt = now + RetryDelay;
            Log.Info($"{code} connect failed ({ex.Message}); retrying in {RetryDelay.TotalSeconds:0}s");
        }
    }

    public async Task PublishTelemetryAsync(TelemetryMessage message, CancellationToken ct)
    {
        try
        {
            await PublishAsync(_telemetryTopic, JsonSerializer.SerializeToUtf8Bytes(message, Json), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Info($"{code} publish failed: {ex.Message}"); // reconnect happens on the next tick
        }
    }

    // Abrupt loss: MQTT 5 "disconnect with Will Message" makes the broker publish the Last Will now.
    public Task DropWithWillAsync() => _client.DisconnectAsync(
        new MqttClientDisconnectOptionsBuilder().WithReason(MqttClientDisconnectOptionsReason.DisconnectWithWillMessage).Build());

    // Shutdown: a clean disconnect does not trigger the Will, so announce "offline" explicitly first.
    public async Task CloseAsync()
    {
        if (!_client.IsConnected)
            return;
        try
        {
            await PublishAsync(_connectionTopic, """{"state":"offline"}"""u8.ToArray(), CancellationToken.None);
            await _client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build());
        }
        catch (Exception ex)
        {
            Log.Info($"{code} clean disconnect failed: {ex.Message}");
        }
    }

    private Task PublishAsync(string topic, byte[] payload, CancellationToken ct) =>
        _client.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(payload)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build(), ct);

    public void Dispose() => _client.Dispose();
}

public static class Log
{
    public static void Info(string message) => Console.WriteLine($"{DateTime.UtcNow:HH:mm:ss} {message}");
}
