namespace FleetMonitor.Api.Modules.Access;

public static class AccessModule
{
    public static IServiceCollection AddAccessModule(this IServiceCollection services)
    {
        services.AddScoped<IAccessService, AccessService>();
        return services;
    }
}
