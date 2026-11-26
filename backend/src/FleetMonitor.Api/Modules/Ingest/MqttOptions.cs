namespace FleetMonitor.Api.Modules.Ingest;

// Configuration section "Mqtt" (env vars: Mqtt__Host, Mqtt__Username, ...).
public sealed class MqttOptions
{
    public const string Section = "Mqtt";

    // Off only in tests, which call the ingest handler directly instead of going through a broker.
    public bool Enabled { get; set; } = true;

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 1883;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";

    // Fixed id + CleanStart=false + session expiry = persistent session: the broker keeps our
    // subscriptions and queues QoS 1 messages while the backend is down. Only one API instance may use it.
    public string ClientId { get; set; } = "fleetmonitor-backend";
    public uint SessionExpirySeconds { get; set; } = 3600;

    // MQTT 5 Receive Maximum: the broker never has more unacknowledged messages in flight to us than this.
    // Must not exceed ChannelCapacity, so the in-memory queue cannot overflow.
    public ushort ReceiveMaximum { get; set; } = 100;
    public int ChannelCapacity { get; set; } = 100;

    // Larger payloads are rejected before parsing (extra is free-form JSON).
    public int MaxPayloadBytes { get; set; } = 16 * 1024;

    public int MaxReconnectDelaySeconds { get; set; } = 30;
}
