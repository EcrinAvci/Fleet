using System.Buffers;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using MQTTnet;
using MQTTnet.Protocol;
using Npgsql;

namespace FleetMonitor.Api.Modules.Ingest;

// Subscribes to the broker and feeds every message, in order, to IngestHandler.
//
//   MQTT client ──(handler: copy + TryWrite, never blocks)──► bounded Channel ──► single consumer
//                                                                                 └─ IngestHandler (DB commit)
//                                                                                 └─ PUBACK
//
// Delivery guarantee: at-least-once. A message is acknowledged only after its transaction commits;
// if the API stops or loses the connection first, the broker redelivers it (persistent session)
// and the (vehicle_id, seq) unique index turns the redelivery into a no-op.
public sealed class MqttIngestService(
    IServiceScopeFactory scopeFactory,
    MqttConnectionState connectionState,
    IOptions<MqttOptions> options,
    TimeProvider clock,
    ILogger<MqttIngestService> logger) : BackgroundService
{
    private static readonly string[] Topics = ["vehicles/+/telemetry", "vehicles/+/connection"];

    private sealed record Incoming(string Topic, byte[] Payload, DateTime ReceivedAt, MqttApplicationMessageReceivedEventArgs Delivery);

    private readonly MqttOptions _options = options.Value;
    private readonly MqttClientFactory _factory = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            logger.LogInformation("MQTT ingest disabled (Mqtt:Enabled=false)");
            return;
        }

        var channel = Channel.CreateBounded<Incoming>(new BoundedChannelOptions(_options.ChannelCapacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait, // we use TryWrite, so "full" is reported, never waited on
        });

        using var client = _factory.CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e => OnMessageReceived(e, channel.Writer);
        client.DisconnectedAsync += e =>
        {
            connectionState.Set(false);
            if (!stoppingToken.IsCancellationRequested)
                logger.LogWarning("Disconnected from MQTT broker: {Reason}", e.ReasonString ?? e.Reason.ToString());
            return Task.CompletedTask;
        };

        var consumer = ConsumeAsync(channel.Reader, stoppingToken);
        try
        {
            await KeepConnectedAsync(client, stoppingToken);
        }
        finally
        {
            channel.Writer.TryComplete();
            if (client.IsConnected)
            {
                // Normal disconnect keeps the session (expiry interval): messages are queued until we return.
                await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), CancellationToken.None);
            }
            await consumer;
        }
    }

    // Reconnect loop with exponential backoff. MQTTnet 5 has no managed client, so this is ours.
    private async Task KeepConnectedAsync(IMqttClient client, CancellationToken ct)
    {
        var clientOptions = new MqttClientOptionsBuilder()
            .WithTcpServer(_options.Host, _options.Port)
            .WithCredentials(_options.Username, _options.Password)
            .WithClientId(_options.ClientId)
            .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V500)
            .WithCleanStart(false)                               // resume the session ...
            .WithSessionExpiryInterval(_options.SessionExpirySeconds) // ... which outlives a disconnect
            .WithReceiveMaximum(_options.ReceiveMaximum)         // flow control: never more unacked messages than the channel holds
            .WithKeepAlivePeriod(TimeSpan.FromSeconds(15))
            .Build();

        var delay = TimeSpan.FromSeconds(1);
        while (!ct.IsCancellationRequested)
        {
            if (!client.IsConnected)
            {
                try
                {
                    var result = await client.ConnectAsync(clientOptions, ct);

                    // Always resubscribe: the broker may have lost the session (expired, broker restart without persistence).
                    var subscribe = _factory.CreateSubscribeOptionsBuilder();
                    foreach (var topic in Topics)
                        subscribe.WithTopicFilter(f => f.WithTopic(topic).WithAtLeastOnceQoS());
                    await client.SubscribeAsync(subscribe.Build(), ct);

                    connectionState.Set(true);
                    delay = TimeSpan.FromSeconds(1);
                    logger.LogInformation("Connected to MQTT broker {Host}:{Port} (session present: {SessionPresent})",
                        _options.Host, _options.Port, result.IsSessionPresent);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    connectionState.Set(false);
                    logger.LogWarning("MQTT connect failed ({Error}); retrying in {Delay}s", ex.Message, delay.TotalSeconds);
                    await DelayAsync(delay, ct);
                    delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, _options.MaxReconnectDelaySeconds));
                    continue;
                }
            }

            await DelayAsync(TimeSpan.FromSeconds(1), ct); // check the connection once per second
        }
    }

    // Runs on the MQTT client's receive loop: must return quickly and never block.
    private Task OnMessageReceived(MqttApplicationMessageReceivedEventArgs e, ChannelWriter<Incoming> writer)
    {
        e.AutoAcknowledge = false; // PUBACK only after the database commit (see ConsumeAsync)

        var message = new Incoming(
            e.ApplicationMessage.Topic,
            e.ApplicationMessage.Payload.ToArray(), // copy: the buffer belongs to the client
            clock.GetUtcNow().UtcDateTime,          // server receive time (last_seen_at)
            e);

        if (!writer.TryWrite(message))
        {
            using var logScope = BeginVehicleScope(message.Topic);
            // Should not happen while ReceiveMaximum <= ChannelCapacity. Ack anyway: an unacked message
            // would hold one of the broker's in-flight slots until the next reconnect.
            logger.LogError("Ingest queue full ({Capacity}); dropping message on {Topic}", _options.ChannelCapacity, message.Topic);
            return e.AcknowledgeAsync(CancellationToken.None);
        }
        return Task.CompletedTask;
    }

    // Single consumer: messages are applied strictly in arrival order.
    private async Task ConsumeAsync(ChannelReader<Incoming> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var message in reader.ReadAllAsync(ct))
            {
                if (await ProcessWithRetryAsync(message, ct))
                    await AcknowledgeAsync(message);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown: unacknowledged messages are redelivered by the broker on the next start.
        }
    }

    // True = done with the message (stored, duplicate, rejected, or a non-transient error): acknowledge it.
    // Transient database errors are retried until they succeed, which holds up the queue on purpose:
    // the broker keeps the backlog instead of us dropping it.
    private async Task<bool> ProcessWithRetryAsync(Incoming message, CancellationToken ct)
    {
        // Every log line written while this message is processed (here, in IngestHandler, by EF Core)
        // carries VehicleCode, so one drone's history can be filtered in the JSON logs.
        using var logScope = BeginVehicleScope(message.Topic);
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<IngestHandler>();
                await handler.HandleAsync(message.Topic, message.Payload, message.ReceivedAt, ct);
                return true;
            }
            catch (Exception ex) when (IsTransient(ex) && !ct.IsCancellationRequested)
            {
                logger.LogWarning("Transient database error on {Topic} ({Error}); retrying in {Delay}s", message.Topic, ex.Message, delay.TotalSeconds);
                await DelayAsync(delay, ct);
                delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Dropping message on {Topic}: processing failed with a non-transient error", message.Topic);
                return true;
            }
        }
    }

    private async Task AcknowledgeAsync(Incoming message)
    {
        try
        {
            await message.Delivery.AcknowledgeAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The connection that delivered it is gone. The broker redelivers on reconnect; the
            // duplicate is ignored by seq. Nothing is lost.
            logger.LogDebug("Could not acknowledge message on {Topic}: {Error}", message.Topic, ex.Message);
        }
    }

    private IDisposable? BeginVehicleScope(string topic) =>
        logger.BeginScope("Vehicle {VehicleCode}", IngestHandler.VehicleCodeOf(topic));

    private static bool IsTransient(Exception ex) => ex switch
    {
        NpgsqlException { IsTransient: true } => true,
        TimeoutException => true,
        { InnerException: { } inner } => IsTransient(inner),
        _ => false,
    };

    private Task DelayAsync(TimeSpan delay, CancellationToken ct) =>
        Task.Delay(delay, clock, ct).ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
