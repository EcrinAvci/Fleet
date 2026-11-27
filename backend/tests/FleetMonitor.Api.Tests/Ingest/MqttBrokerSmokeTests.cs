using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Ingest;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace FleetMonitor.Api.Tests.Ingest;

// End-to-end through a real Mosquitto: MqttIngestService (connect, subscribe, channel, consumer,
// manual ack) -> IngestHandler -> PostgreSQL. Everything else in Ingest is tested on the handler directly.
[Collection("Api")]
public class MqttBrokerSmokeTests(ApiFixture api) : IAsyncLifetime
{
    // Test-only broker config: anonymous access, no persistence. Auth and ACLs are covered by the compose setup.
    private const string MosquittoConfig = """
        listener 1883
        allow_anonymous true
        persistence false
        log_dest stdout
        """;

    private readonly IContainer _mosquitto = new ContainerBuilder("eclipse-mosquitto:2.1.4-alpine")
        .WithResourceMapping(Encoding.UTF8.GetBytes(MosquittoConfig), FilePath.Of("/mosquitto/config/mosquitto.conf"))
        .WithPortBinding(1883, assignRandomHostPort: true)
        .WithTmpfsMount("/mosquitto/data") // the image's VOLUMEs: tmpfs, so no volume is ever created
        .WithTmpfsMount("/mosquitto/log")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("running"))
        .Build();

    private ApiFactory _factory = null!;

    public async Task InitializeAsync()
    {
        await _mosquitto.StartAsync();
        _factory = new ApiFactory(api.ConnectionString, new Dictionary<string, string?>
        {
            ["Mqtt:Enabled"] = "true",
            ["Mqtt:Host"] = _mosquitto.Hostname,
            ["Mqtt:Port"] = _mosquitto.GetMappedPublicPort(1883).ToString(),
            ["Mqtt:Username"] = "backend",
            ["Mqtt:Password"] = "unused-anonymous-broker",
            ["Mqtt:ClientId"] = $"test-backend-{Guid.NewGuid():N}",
        });
        _ = _factory.Server; // start the host, and with it MqttIngestService
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _mosquitto.DisposeAsync();
    }

    [Fact]
    public async Task Telemetry_published_to_the_broker_updates_the_vehicle_state()
    {
        var (vehicleId, code) = await api.CreateTestVehicleAsync("Istanbul");
        var connection = _factory.Services.GetRequiredService<MqttConnectionState>();
        await WaitUntilAsync(() => Task.FromResult(connection.IsConnected), "backend connected to the broker");

        using var publisher = new MqttClientFactory().CreateMqttClient();
        await publisher.ConnectAsync(new MqttClientOptionsBuilder()
            .WithTcpServer(_mosquitto.Hostname, _mosquitto.GetMappedPublicPort(1883))
            .WithProtocolVersion(MqttProtocolVersion.V500)
            .Build());
        var ts = DateTime.UtcNow;
        await publisher.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic($"vehicles/{code}/telemetry")
            .WithPayload($$$"""{"seq":1,"ts":"{{{ts:O}}}","status":"Active","lat":41.01,"lon":28.98,"altitudeM":120.5,"batteryPct":76,"speedMps":12.3,"headingDeg":270,"extra":{"motorTempC":48.2}}""")
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .Build());

        await WaitUntilAsync(async () =>
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var state = await db.VehicleStates.AsNoTracking().SingleAsync(s => s.VehicleId == vehicleId);
            return state.Connectivity == Connectivity.Online && state.BatteryPct == 76 && state.Status == VehicleStatus.Active;
        }, "vehicle state updated from the MQTT message");
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (await condition())
                return;
            await Task.Delay(100);
        }
        Assert.Fail($"Timed out waiting for: {what}");
    }
}
