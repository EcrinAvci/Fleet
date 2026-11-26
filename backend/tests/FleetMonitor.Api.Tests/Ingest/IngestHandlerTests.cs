using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Ingest;
using FleetMonitor.Api.Modules.Realtime;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests.Ingest;

// The ingest rules, tested on IngestHandler directly (no broker), against a real PostgreSQL.
[Collection("Api")]
public class IngestHandlerTests(ApiFixture api) : IAsyncLifetime
{
    private RecordingPublisher _publisher = null!;
    private ApiFactory _factory = null!;
    private static readonly DateTime T0 = new(2026, 11, 25, 11, 0, 0, DateTimeKind.Utc);

    public Task InitializeAsync()
    {
        _factory = new ApiFactory(api.ConnectionString, configureServices: s =>
        {
            s.AddSingleton<IVehicleChangePublisher>(sp =>
                _publisher = new RecordingPublisher(sp.GetRequiredService<IServiceScopeFactory>()));
        });
        _ = _factory.Services; // build the host so the publisher exists
        _publisher = (RecordingPublisher)_factory.Services.GetRequiredService<IVehicleChangePublisher>();
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _factory.DisposeAsync().AsTask();

    // ---- helpers ----

    private static string Telemetry(long seq, DateTime ts, string status = "Active", double lat = 41.01, double lon = 28.98, double battery = 76,
        string extra = """{"motorTempC":48.2}""") =>
        // Invariant culture: with a Turkish region setting 41.01 would otherwise be written as "41,01".
        string.Create(CultureInfo.InvariantCulture, $$"""
        {"seq":{{seq}},"ts":"{{ts:O}}","status":"{{status}}","lat":{{lat}},"lon":{{lon}},"altitudeM":120.5,"batteryPct":{{battery}},"speedMps":12.3,"headingDeg":270.0,"extra":{{extra}}}
        """);

    private async Task<IngestResult> SendAsync(string code, string kind, string json, DateTime? receivedAt = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<IngestHandler>();
        return await handler.HandleAsync($"vehicles/{code}/{kind}", Encoding.UTF8.GetBytes(json), receivedAt ?? T0.AddSeconds(30), CancellationToken.None);
    }

    private async Task<(VehicleState State, List<Telemetry> History, List<VehicleEvent> Events)> LoadAsync(Guid vehicleId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (
            await db.VehicleStates.AsNoTracking().SingleAsync(s => s.VehicleId == vehicleId),
            await db.Telemetry.AsNoTracking().Where(t => t.VehicleId == vehicleId).OrderBy(t => t.Seq).ToListAsync(),
            await db.VehicleEvents.AsNoTracking().Where(e => e.VehicleId == vehicleId).OrderBy(e => e.Id).ToListAsync());
    }

    // ---- telemetry ----

    [Fact]
    public async Task Valid_message_is_stored_and_updates_the_latest_state()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");

        var result = await SendAsync(code, "telemetry", Telemetry(1042, T0));

        Assert.Equal(IngestOutcome.Stored, result.Outcome);
        var (state, history, _) = await LoadAsync(id);
        Assert.Single(history);
        Assert.Equal(VehicleStatus.Active, state.Status);
        Assert.Equal(Connectivity.Online, state.Connectivity);
        Assert.Equal(T0, state.LastTelemetryAt);
        Assert.Equal(T0.AddSeconds(30), state.LastSeenAt);
        Assert.Equal(76, state.BatteryPct);
        Assert.Equal(48.2, state.Extra!.RootElement.GetProperty("motorTempC").GetDouble());
        Assert.Contains(_publisher.StateChanges, c => c.VehicleId == id);
    }

    [Fact]
    public async Task Out_of_order_message_is_stored_in_history_but_does_not_overwrite_the_state()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(2, T0.AddSeconds(10), battery: 70));

        var late = await SendAsync(code, "telemetry", Telemetry(1, T0, battery: 90, status: "Idle"));

        Assert.Equal(IngestOutcome.StoredLate, late.Outcome);
        var (state, history, _) = await LoadAsync(id);
        Assert.Equal(2, history.Count);                    // both in history
        Assert.Equal(T0.AddSeconds(10), state.LastTelemetryAt); // state still from the newer message
        Assert.Equal(70, state.BatteryPct);
        Assert.Equal(VehicleStatus.Active, state.Status);
        Assert.Single(_publisher.StateChanges, c => c.VehicleId == id); // only the first one was broadcast
    }

    [Fact]
    public async Task Newer_ts_wins_even_with_a_lower_seq()
    {
        // Ordering is by ts, never by seq (seq only de-duplicates).
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(500, T0));

        var result = await SendAsync(code, "telemetry", Telemetry(10, T0.AddSeconds(5), battery: 60));

        Assert.Equal(IngestOutcome.Stored, result.Outcome);
        Assert.Equal(60, (await LoadAsync(id)).State.BatteryPct);
    }

    [Fact]
    public async Task Duplicate_seq_is_ignored()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(7, T0));

        // QoS 1 redelivery: same seq (even with different content) changes nothing.
        var duplicate = await SendAsync(code, "telemetry", Telemetry(7, T0.AddSeconds(5), battery: 10));

        Assert.Equal(IngestOutcome.Duplicate, duplicate.Outcome);
        var (state, history, _) = await LoadAsync(id);
        Assert.Single(history);
        Assert.Equal(76, state.BatteryPct);
        Assert.Single(_publisher.StateChanges, c => c.VehicleId == id);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"seq":1,"ts":"2026-11-25T11:00:00Z","status":"Active","lat":91,"lon":28,"batteryPct":50}""")]
    [InlineData("""{"seq":1,"ts":"2026-11-25T11:00:00Z","status":"Active","lat":41,"lon":-181,"batteryPct":50}""")]
    [InlineData("""{"seq":1,"ts":"2026-11-25T11:00:00Z","status":"Active","lat":41,"lon":28,"batteryPct":100.5}""")]
    [InlineData("""{"seq":1,"ts":"2026-11-25T11:00:00Z","status":"Flying","lat":41,"lon":28,"batteryPct":50}""")]
    [InlineData("""{"seq":1,"ts":"2026-11-25T11:00:00Z","status":"Active","lat":41,"batteryPct":50}""")]
    [InlineData("""{"seq":1,"ts":"not a date","status":"Active","lat":41,"lon":28,"batteryPct":50}""")]
    [InlineData("""{"seq":1,"ts":"2026-11-25T11:00:00Z","status":"Active","lat":41,"lon":28,"batteryPct":50,"headingDeg":360}""")]
    [InlineData("""{"seq":1,"ts":"2026-11-25T11:00:00Z","status":"Active","lat":41,"lon":28,"batteryPct":50,"extra":[1,2]}""")]
    public async Task Invalid_payload_is_rejected_and_nothing_is_stored(string json)
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");

        var result = await SendAsync(code, "telemetry", json);

        Assert.Equal(IngestOutcome.Rejected, result.Outcome);
        var (state, history, events) = await LoadAsync(id);
        Assert.Empty(history);
        Assert.Empty(events);
        Assert.Equal(Connectivity.Offline, state.Connectivity);
    }

    [Fact]
    public async Task Timestamp_more_than_5_minutes_in_the_future_is_rejected()
    {
        var (_, code) = await api.CreateTestVehicleAsync("Istanbul");

        var tooFar = await SendAsync(code, "telemetry", Telemetry(1, T0.AddMinutes(6)), receivedAt: T0);
        var withinSkew = await SendAsync(code, "telemetry", Telemetry(2, T0.AddMinutes(4)), receivedAt: T0);

        Assert.Equal(IngestOutcome.Rejected, tooFar.Outcome);
        Assert.Equal(IngestOutcome.Stored, withinSkew.Outcome);
    }

    [Fact]
    public async Task Oversized_payload_is_rejected()
    {
        var (_, code) = await api.CreateTestVehicleAsync("Istanbul");
        var bigExtra = $$"""{"blob":"{{new string('x', 17_000)}}"}""";

        var result = await SendAsync(code, "telemetry", Telemetry(1, T0, extra: bigExtra));

        Assert.Equal(IngestOutcome.Rejected, result.Outcome);
    }

    [Fact]
    public async Task Unknown_vehicle_is_ignored()
    {
        var result = await SendAsync("NOPE-404", "telemetry", Telemetry(1, T0));

        Assert.Equal(IngestOutcome.UnknownVehicle, result.Outcome);
    }

    [Fact]
    public async Task Unexpected_topic_is_rejected()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<IngestHandler>();

        var result = await handler.HandleAsync("vehicles/DRN-IST-01/telemetry/extra", "{}"u8.ToArray(), T0, CancellationToken.None);

        Assert.Equal(IngestOutcome.Rejected, result.Outcome);
    }

    [Fact]
    public async Task Status_change_writes_an_event_and_same_status_does_not()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(1, T0, status: "Active"));
        await SendAsync(code, "telemetry", Telemetry(2, T0.AddSeconds(1), status: "Active"));

        await SendAsync(code, "telemetry", Telemetry(3, T0.AddSeconds(2), status: "Fault"));

        var statusEvents = (await LoadAsync(id)).Events.Where(e => e.Type == VehicleEventType.StatusChanged).ToList();
        Assert.Equal(2, statusEvents.Count); // (no data) -> Active, Active -> Fault
        Assert.Equal((null, "Active"), (statusEvents[0].FromValue, statusEvents[0].ToValue));
        Assert.Equal(("Active", "Fault"), (statusEvents[1].FromValue, statusEvents[1].ToValue));
    }

    [Fact]
    public async Task Status_change_uses_vehicle_time_and_connectivity_uses_server_time()
    {
        // A message from a backend outage, processed two hours after the vehicle sent it.
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        var processedAt = T0.AddHours(2);

        await SendAsync(code, "telemetry", Telemetry(1, T0, status: "Charging"), receivedAt: processedAt);

        var events = (await LoadAsync(id)).Events;
        var statusChanged = Assert.Single(events, e => e.Type == VehicleEventType.StatusChanged);
        var cameOnline = Assert.Single(events, e => e.Type == VehicleEventType.CameOnline);
        Assert.Equal((T0, processedAt), (statusChanged.OccurredAt, statusChanged.ReceivedAt));         // vehicle fact
        Assert.Equal((processedAt, processedAt), (cameOnline.OccurredAt, cameOnline.ReceivedAt));     // server fact
    }

    [Fact]
    public async Task Offline_event_uses_server_time()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(1, T0), receivedAt: T0);

        await SendAsync(code, "connection", """{"state":"offline"}""", receivedAt: T0.AddMinutes(3));

        var wentOffline = Assert.Single((await LoadAsync(id)).Events, e => e.Type == VehicleEventType.WentOffline);
        Assert.Equal((T0.AddMinutes(3), T0.AddMinutes(3)), (wentOffline.OccurredAt, wentOffline.ReceivedAt));
    }

    [Fact]
    public async Task Late_message_does_not_write_a_status_event()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(2, T0.AddSeconds(10), status: "Active"));

        await SendAsync(code, "telemetry", Telemetry(1, T0, status: "Fault"));

        Assert.Single((await LoadAsync(id)).Events, e => e.Type == VehicleEventType.StatusChanged);
    }

    [Fact]
    public async Task First_message_brings_an_offline_vehicle_online_with_an_event()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");

        await SendAsync(code, "telemetry", Telemetry(1, T0));
        await SendAsync(code, "telemetry", Telemetry(2, T0.AddSeconds(1)));

        var events = (await LoadAsync(id)).Events;
        Assert.Single(events, e => e.Type == VehicleEventType.CameOnline); // once, not per message
    }

    [Fact]
    public async Task Publisher_is_called_only_after_the_commit()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");

        await SendAsync(code, "telemetry", Telemetry(1, T0));

        // The recording publisher looked at the database from a separate connection when it was called:
        // the row was already visible there, i.e. committed.
        Assert.Contains(id, _publisher.VehiclesVisibleAtPublishTime);
    }

    // ---- version ----

    [Fact]
    public async Task Every_write_increments_the_version_and_no_ops_do_not()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        async Task<long> VersionAsync() => (await LoadAsync(id)).State.Version;
        Assert.Equal(0, await VersionAsync());

        await SendAsync(code, "telemetry", Telemetry(2, T0.AddSeconds(10)));        // newer
        Assert.Equal(1, await VersionAsync());
        await SendAsync(code, "telemetry", Telemetry(1, T0));                       // late: last_seen_at changes
        Assert.Equal(2, await VersionAsync());
        await SendAsync(code, "telemetry", Telemetry(1, T0));                       // duplicate: no-op
        Assert.Equal(2, await VersionAsync());
        await SendAsync(code, "connection", """{"state":"offline"}""");          // Last Will
        Assert.Equal(3, await VersionAsync());
        await SendAsync(code, "connection", """{"state":"offline"}""");          // already offline: no-op
        Assert.Equal(3, await VersionAsync());
        await SendAsync(code, "telemetry", Telemetry(3, T0.AddSeconds(20), lat: 95)); // rejected: no-op
        Assert.Equal(3, await VersionAsync());
    }

    [Fact]
    public async Task ConnectivityChanged_carries_the_version_after_the_change()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(1, T0));

        await SendAsync(code, "connection", """{"state":"offline"}""");

        var change = Assert.Single(_publisher.ConnectivityChanges, c => c.VehicleId == id);
        Assert.Equal((await LoadAsync(id)).State.Version, change.Version);
    }

    // ---- connection topic ----

    [Fact]
    public async Task Offline_message_marks_the_vehicle_offline_with_an_event()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(1, T0));

        var result = await SendAsync(code, "connection", """{"state":"offline"}""");

        Assert.Equal(IngestOutcome.WentOffline, result.Outcome);
        var (state, _, events) = await LoadAsync(id);
        Assert.Equal(Connectivity.Offline, state.Connectivity);
        Assert.Equal(T0, state.LastTelemetryAt); // the last known data stays
        Assert.Single(events, e => e.Type == VehicleEventType.WentOffline);
        Assert.Contains(_publisher.ConnectivityChanges, c => c.VehicleId == id && c.Connectivity == Connectivity.Offline);
    }

    [Fact]
    public async Task Repeated_offline_message_writes_only_one_event()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(1, T0));
        await SendAsync(code, "connection", """{"state":"offline"}""");

        var again = await SendAsync(code, "connection", """{"state":"offline"}""");

        Assert.Equal(IngestOutcome.Ignored, again.Outcome);
        Assert.Single((await LoadAsync(id)).Events, e => e.Type == VehicleEventType.WentOffline);
    }

    [Fact]
    public async Task Online_announcement_does_not_mark_the_vehicle_online()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");

        var result = await SendAsync(code, "connection", """{"state":"online"}""");

        Assert.Equal(IngestOutcome.Ignored, result.Outcome);
        Assert.Equal(Connectivity.Offline, (await LoadAsync(id)).State.Connectivity);
    }

    [Fact]
    public async Task Late_message_after_offline_brings_the_vehicle_back_online_without_touching_state()
    {
        var (id, code) = await api.CreateTestVehicleAsync("Istanbul");
        await SendAsync(code, "telemetry", Telemetry(2, T0.AddSeconds(10), battery: 70));
        await SendAsync(code, "connection", """{"state":"offline"}""");

        var late = await SendAsync(code, "telemetry", Telemetry(1, T0, battery: 99));

        Assert.Equal(IngestOutcome.StoredLate, late.Outcome);
        var (state, _, events) = await LoadAsync(id);
        Assert.Equal(Connectivity.Online, state.Connectivity);
        Assert.Equal(70, state.BatteryPct);
        Assert.Equal(2, events.Count(e => e.Type == VehicleEventType.CameOnline));
        Assert.Contains(_publisher.ConnectivityChanges, c => c.VehicleId == id && c.Connectivity == Connectivity.Online);
    }

    // Records what was published and checks, from its own DbContext, that the change is committed.
    private sealed class RecordingPublisher(IServiceScopeFactory scopes) : IVehicleChangePublisher
    {
        public ConcurrentBag<VehicleStateChanged> StateChanges { get; } = [];
        public ConcurrentBag<VehicleConnectivityChanged> ConnectivityChanges { get; } = [];
        public ConcurrentBag<Guid> VehiclesVisibleAtPublishTime { get; } = [];

        public async Task PublishStateChangedAsync(VehicleStateChanged change, CancellationToken ct)
        {
            StateChanges.Add(change);
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (await db.Telemetry.AnyAsync(t => t.VehicleId == change.VehicleId, ct))
                VehiclesVisibleAtPublishTime.Add(change.VehicleId);
        }

        public Task PublishConnectivityChangedAsync(VehicleConnectivityChanged change, CancellationToken ct)
        {
            ConnectivityChanges.Add(change);
            return Task.CompletedTask;
        }
    }
}
