namespace FleetMonitor.Simulator;

// Flight, battery and status of one simulated drone. No I/O: Step() advances the simulation,
// NextMessage() produces the telemetry to publish.
//
// Status cycle: Active (flies the waypoint loop, battery drains) -> below 20 % Charging (on the ground)
// -> at 100 % Idle for a few seconds -> Active. Occasionally Fault for ~30 s while flying.
public sealed class DroneModel
{
    private const double MetersPerDegree = 111_320;
    private const double CruiseSpeedMps = 12;
    private const double CruiseAltitudeM = 120;
    private const double DrainPerSecond = 0.25;   // % per second while Active (~5 min from 100 % to 20 %)
    private const double ChargePerSecond = 1.5;   // % per second while Charging
    private const double FaultChancePerSecond = 1.0 / 400;
    private static readonly TimeSpan IdleDuration = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FaultDuration = TimeSpan.FromSeconds(30);

    private readonly List<(double Lat, double Lon)> _waypoints;
    private int _nextWaypoint = 1;
    private DateTime _statusUntil = DateTime.MinValue;
    private long _seq;

    public string Code { get; }
    public string Status { get; private set; } = "Active";
    public double Lat { get; private set; }
    public double Lon { get; private set; }
    public double AltitudeM { get; private set; }
    public double BatteryPct { get; private set; }
    public double SpeedMps { get; private set; }
    public double HeadingDeg { get; private set; }

    public DroneModel(string code, (double Lat, double Lon) cityCenter, Random random, DateTime startedAt)
    {
        Code = code;
        _waypoints = CreateLoop(cityCenter, random);
        (Lat, Lon) = _waypoints[0];
        AltitudeM = CruiseAltitudeM;
        BatteryPct = 40 + random.NextDouble() * 60;

        // seq starts at the Unix time in ms, so a restarted simulator never reuses a seq that is already
        // stored (the backend would drop it as a duplicate). One message per second uses up 1 of the
        // 1,000 values per second that the clock moves on.
        _seq = new DateTimeOffset(startedAt).ToUnixTimeMilliseconds();
    }

    // City from the code: DRN-IST-.. -> Istanbul, DRN-ANK-.. -> Ankara, anything else -> Istanbul.
    public static (double Lat, double Lon) CityCenterFor(string code) =>
        code.Contains("-ANK-", StringComparison.OrdinalIgnoreCase) ? (39.93, 32.86) : (41.01, 28.98);

    public void Step(TimeSpan elapsed, DateTime now, Random random)
    {
        var dt = elapsed.TotalSeconds;
        switch (Status)
        {
            case "Active":
                Fly(dt);
                BatteryPct = Math.Max(0, BatteryPct - DrainPerSecond * dt * (0.8 + random.NextDouble() * 0.4));
                if (BatteryPct < 20)
                    Land("Charging");
                else if (random.NextDouble() < FaultChancePerSecond * dt)
                {
                    Status = "Fault"; // hovers in place
                    SpeedMps = 0;
                    _statusUntil = now + FaultDuration;
                }
                break;

            case "Charging":
                BatteryPct = Math.Min(100, BatteryPct + ChargePerSecond * dt);
                if (BatteryPct >= 100)
                {
                    Status = "Idle";
                    _statusUntil = now + IdleDuration;
                }
                break;

            case "Idle":
                if (now >= _statusUntil)
                    TakeOff();
                break;

            case "Fault":
                BatteryPct = Math.Max(0, BatteryPct - DrainPerSecond * 0.5 * dt);
                if (now >= _statusUntil)
                    Status = "Active";
                break;
        }
    }

    public TelemetryMessage NextMessage(DateTime now, Random random) => new(
        Seq: ++_seq,
        Ts: now,
        Status: Status,
        Lat: Math.Round(Lat, 6),
        Lon: Math.Round(Lon, 6),
        AltitudeM: Math.Round(AltitudeM + (AltitudeM > 0 ? random.NextDouble() * 2 - 1 : 0), 1),
        BatteryPct: Math.Round(BatteryPct, 1),
        SpeedMps: Math.Round(SpeedMps, 1),
        HeadingDeg: Math.Round(HeadingDeg, 1) % 360,
        Extra: new Dictionary<string, double> { ["motorTempC"] = Math.Round(30 + SpeedMps * 1.5 + random.NextDouble() * 2, 1) });

    private void Fly(double dt)
    {
        var (targetLat, targetLon) = _waypoints[_nextWaypoint];
        var north = (targetLat - Lat) * MetersPerDegree;
        var east = (targetLon - Lon) * MetersPerDegree * Math.Cos(Lat * Math.PI / 180);
        var distance = Math.Sqrt(north * north + east * east);
        var step = CruiseSpeedMps * dt;

        SpeedMps = CruiseSpeedMps;
        AltitudeM = CruiseAltitudeM;
        HeadingDeg = (Math.Atan2(east, north) * 180 / Math.PI + 360) % 360;

        if (distance <= step)
        {
            (Lat, Lon) = (targetLat, targetLon);
            _nextWaypoint = (_nextWaypoint + 1) % _waypoints.Count;
        }
        else
        {
            Lat += (targetLat - Lat) * step / distance;
            Lon += (targetLon - Lon) * step / distance;
        }
    }

    private void Land(string status)
    {
        Status = status;
        SpeedMps = 0;
        AltitudeM = 0;
    }

    private void TakeOff()
    {
        Status = "Active";
        AltitudeM = CruiseAltitudeM;
    }

    // Six waypoints on a rough circle 1.5-4 km around the city center.
    private static List<(double Lat, double Lon)> CreateLoop((double Lat, double Lon) center, Random random)
    {
        var start = random.NextDouble() * 360;
        return Enumerable.Range(0, 6).Select(i =>
        {
            var angle = (start + i * 60 + random.NextDouble() * 20) * Math.PI / 180;
            var radius = 1_500 + random.NextDouble() * 2_500;
            return (
                center.Lat + radius * Math.Cos(angle) / MetersPerDegree,
                center.Lon + radius * Math.Sin(angle) / (MetersPerDegree * Math.Cos(center.Lat * Math.PI / 180)));
        }).ToList();
    }
}

// Serialized as the MQTT contract in CLAUDE.md (camelCase, ts in ISO 8601 UTC).
public sealed record TelemetryMessage(
    long Seq,
    DateTime Ts,
    string Status,
    double Lat,
    double Lon,
    double AltitudeM,
    double BatteryPct,
    double SpeedMps,
    double HeadingDeg,
    Dictionary<string, double> Extra);
