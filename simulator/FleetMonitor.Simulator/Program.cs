// FleetMonitor drone simulator: plays the role of the vehicles. Each drone has its own MQTT client and
// publishes telemetry to vehicles/{code}/telemetry every interval (QoS 1).
//
// Connectivity problems it produces on purpose (see CLAUDE.md "Simulator"):
//  - every SIM_DROP_EVERY_SECONDS one drone drops its connection abruptly for SIM_OUTAGE_SECONDS
//    (disconnect "with Will Message", so the broker publishes its Last Will);
//  - every SIM_SILENCE_EVERY_SECONDS one drone stays connected but sends nothing for SIM_OUTAGE_SECONDS
//    (only the backend's offline monitor can notice that).

using System.Runtime.InteropServices;
using FleetMonitor.Simulator;

var options = SimulatorOptions.FromEnvironment();
var random = new Random(options.RandomSeed); // same seed -> same routes and same chaos sequence
var startedAt = DateTime.UtcNow;

using var shutdown = new CancellationTokenSource();
// SIGTERM (docker stop) and Ctrl+C: stop the loop and disconnect cleanly instead of being killed.
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; shutdown.Cancel(); });
using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; shutdown.Cancel(); });

var drones = options.VehicleCodes
    .Select(code => new SimulatedDrone(
        new DroneModel(code, DroneModel.CityCenterFor(code), random, startedAt),
        new DroneConnection(code, options)))
    .ToList();

Log.Info($"Simulating {drones.Count} drones on {options.Host}:{options.Port} every {options.Interval.TotalMilliseconds:0} ms (seed {options.RandomSeed})");

var nextDrop = startedAt + options.DropEvery;
var nextSilence = startedAt + options.SilenceEvery;
var previousTick = startedAt;
using var timer = new PeriodicTimer(options.Interval);

try
{
    while (await timer.WaitForNextTickAsync(shutdown.Token))
    {
        var now = DateTime.UtcNow;
        var elapsed = now - previousTick;
        previousTick = now;

        // Chaos: at most one new outage of each kind at a time, never on a drone that already has one.
        if (options.DropEvery > TimeSpan.Zero && now >= nextDrop)
        {
            nextDrop = now + options.DropEvery;
            if (PickHealthy(drones, now, random) is { } victim)
            {
                Log.Info($"{victim.Model.Code} drops its connection for {options.OutageLength.TotalSeconds:0}s (Last Will)");
                victim.OfflineUntil = now + options.OutageLength;
                await victim.Connection.DropWithWillAsync();
            }
        }
        if (options.SilenceEvery > TimeSpan.Zero && now >= nextSilence)
        {
            nextSilence = now + options.SilenceEvery;
            if (PickHealthy(drones, now, random) is { } victim)
            {
                Log.Info($"{victim.Model.Code} stays connected but goes silent for {options.OutageLength.TotalSeconds:0}s");
                victim.SilentUntil = now + options.OutageLength;
            }
        }

        // Simulation first, sequentially (deterministic use of the shared Random) ...
        var messages = drones.Select(d =>
        {
            d.Model.Step(elapsed, now, random);
            return d.ShouldPublish(now) ? d.Model.NextMessage(now, random) : null;
        }).ToList();

        // ... then I/O for all drones in parallel.
        await Task.WhenAll(drones.Select(async (d, i) =>
        {
            if (now < d.OfflineUntil)
                return; // outage: stays disconnected
            await d.Connection.EnsureConnectedAsync(now, shutdown.Token);
            if (messages[i] is { } message && d.Connection.IsConnected)
                await d.Connection.PublishTelemetryAsync(message, shutdown.Token);
        }));
    }
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
}

Log.Info("Shutting down: announcing offline and disconnecting");
await Task.WhenAll(drones.Select(d => d.Connection.CloseAsync()));
drones.ForEach(d => d.Connection.Dispose());

static SimulatedDrone? PickHealthy(List<SimulatedDrone> drones, DateTime now, Random random)
{
    var healthy = drones.Where(d => now >= d.OfflineUntil && now >= d.SilentUntil && d.Connection.IsConnected).ToList();
    return healthy.Count == 0 ? null : healthy[random.Next(healthy.Count)];
}

sealed class SimulatedDrone(DroneModel model, DroneConnection connection)
{
    public DroneModel Model { get; } = model;
    public DroneConnection Connection { get; } = connection;
    public DateTime OfflineUntil { get; set; } = DateTime.MinValue;
    public DateTime SilentUntil { get; set; } = DateTime.MinValue;

    // seq only advances for messages that are actually sent.
    public bool ShouldPublish(DateTime now) => now >= OfflineUntil && now >= SilentUntil;
}
