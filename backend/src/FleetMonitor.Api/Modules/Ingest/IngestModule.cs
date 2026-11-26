using FleetMonitor.Api.Modules.Realtime;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Modules.Ingest;

public static class IngestModule
{
    public static IServiceCollection AddIngestModule(this IServiceCollection services)
    {
        services.AddOptions<MqttOptions>()
            .BindConfiguration(MqttOptions.Section)
            .Validate(o => !o.Enabled || (o.Username.Length > 0 && o.Password.Length > 0), "Mqtt:Username and Mqtt:Password are required.")
            .Validate(o => o.ReceiveMaximum >= 1 && o.ReceiveMaximum <= o.ChannelCapacity, "Mqtt:ReceiveMaximum must be between 1 and Mqtt:ChannelCapacity.")
            .ValidateOnStart();

        services.AddSingleton<MqttConnectionState>();
        services.AddScoped<IngestHandler>();
        services.AddHostedService<MqttIngestService>();

        // Phase 4 replaces this with the SignalR broadcaster.
        services.AddSingleton<IVehicleChangePublisher, NoOpVehicleChangePublisher>();

        services.AddHealthChecks().AddCheck<MqttHealthCheck>("mqtt");
        return services;
    }
}
