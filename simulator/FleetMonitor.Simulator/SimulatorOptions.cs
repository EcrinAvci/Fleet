namespace FleetMonitor.Simulator;

// All configuration comes from environment variables (see docker-compose.yml and README).
public sealed record SimulatorOptions(
    string Host,
    int Port,
    string Username,
    string Password,
    IReadOnlyList<string> VehicleCodes,
    TimeSpan Interval,
    int RandomSeed,
    TimeSpan DropEvery,     // how often one drone drops its connection abruptly (0 = never)
    TimeSpan SilenceEvery,  // how often one drone stays connected but goes silent (0 = never)
    TimeSpan OutageLength)
{
    public static SimulatorOptions FromEnvironment() => new(
        Host: Env("MQTT_HOST", "localhost"),
        Port: int.Parse(Env("MQTT_PORT", "1883")),
        Username: Required("MQTT_USERNAME"),
        Password: Required("MQTT_PASSWORD"),
        VehicleCodes: Env("SIM_VEHICLE_CODES", "DRN-IST-01,DRN-IST-02,DRN-IST-03,DRN-ANK-01,DRN-ANK-02,DRN-ANK-03")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        Interval: TimeSpan.FromMilliseconds(int.Parse(Env("SIM_INTERVAL_MS", "1000"))),
        RandomSeed: int.Parse(Env("SIM_RANDOM_SEED", "42")),
        DropEvery: TimeSpan.FromSeconds(int.Parse(Env("SIM_DROP_EVERY_SECONDS", "180"))),
        SilenceEvery: TimeSpan.FromSeconds(int.Parse(Env("SIM_SILENCE_EVERY_SECONDS", "300"))),
        OutageLength: TimeSpan.FromSeconds(int.Parse(Env("SIM_OUTAGE_SECONDS", "90"))));

    // The generated record ToString() would print Password.
    public override string ToString() =>
        $"SimulatorOptions {{ Host = {Host}, Port = {Port}, Username = {Username}, Password = ***, Vehicles = {VehicleCodes.Count} }}";

    private static string Env(string name, string fallback) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : fallback;

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"Environment variable {name} is required.");
}
