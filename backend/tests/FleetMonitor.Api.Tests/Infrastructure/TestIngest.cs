using System.Globalization;
using System.Text;
using FleetMonitor.Api.Modules.Ingest;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests.Infrastructure;

// Feeds messages into a running API through IngestHandler, i.e. the same path as the MQTT subscriber
// (commit -> IVehicleChangePublisher -> SignalR).
public static class TestIngest
{
    private static long _seq;

    public static Task<IngestResult> TelemetryAsync(ApiFactory factory, string code, string status = "Active", double battery = 76, DateTime? ts = null) =>
        SendAsync(factory, $"vehicles/{code}/telemetry", string.Create(CultureInfo.InvariantCulture,
            $$$"""{"seq":{{{Interlocked.Increment(ref _seq)}}},"ts":"{{{(ts ?? DateTime.UtcNow):O}}}","status":"{{{status}}}","lat":41.01,"lon":28.98,"altitudeM":120.5,"batteryPct":{{{battery}}},"speedMps":12.3,"headingDeg":270,"extra":{"motorTempC":48.2}}"""));

    public static Task<IngestResult> LastWillAsync(ApiFactory factory, string code) =>
        SendAsync(factory, $"vehicles/{code}/connection", """{"state":"offline"}""");

    private static async Task<IngestResult> SendAsync(ApiFactory factory, string topic, string json)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<IngestHandler>();
        return await handler.HandleAsync(topic, Encoding.UTF8.GetBytes(json), DateTime.UtcNow, CancellationToken.None);
    }
}
