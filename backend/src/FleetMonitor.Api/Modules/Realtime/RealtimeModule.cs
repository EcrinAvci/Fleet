using System.Text.Json.Serialization;

namespace FleetMonitor.Api.Modules.Realtime;

public static class RealtimeModule
{
    public static IServiceCollection AddRealtimeModule(this IServiceCollection services)
    {
        services.AddOptions<RealtimeOptions>().BindConfiguration(RealtimeOptions.Section).ValidateDataAnnotations().ValidateOnStart();

        // Same JSON as REST: camelCase (SignalR default) and enums as strings.
        services.AddSignalR()
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        services.AddSingleton<UserConnectionRegistry>();
        services.AddSingleton<IUserConnectionRegistry>(sp => sp.GetRequiredService<UserConnectionRegistry>());

        // One instance is both the publisher (used by Ingest and the offline monitor) and the background sender.
        services.AddSingleton<VehicleBroadcaster>();
        services.AddSingleton<IVehicleChangePublisher>(sp => sp.GetRequiredService<VehicleBroadcaster>());
        services.AddHostedService(sp => sp.GetRequiredService<VehicleBroadcaster>());

        services.AddSingleton<OfflineMonitor>();
        services.AddHostedService(sp => sp.GetRequiredService<OfflineMonitor>());
        return services;
    }

    public static IEndpointRouteBuilder MapRealtimeEndpoints(this IEndpointRouteBuilder app)
    {
        // Authenticated by the fallback policy. Connections are closed when the access token expires;
        // the client reconnects with a fresh token (and is re-evaluated by the Access module).
        app.MapHub<VehicleHub>("/hubs/vehicles", o => o.CloseOnAuthenticationExpiration = true);
        return app;
    }
}
