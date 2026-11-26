using System.Collections.Concurrent;
using System.Data.Common;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests.Vehicles;

// Guards against N+1: the vehicle list must be a single SQL query however many vehicles there are.
[Collection("Api")]
public class VehicleListQueryTests(ApiFixture api) : IAsyncLifetime
{
    private readonly CommandRecorder _recorder = new();
    private ApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new ApiFactory(api.ConnectionString,
            configureServices: s => s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(_recorder)));
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _factory.DisposeAsync().AsTask();

    [Fact]
    public async Task Vehicle_list_reads_vehicles_states_and_fleet_names_in_one_query()
    {
        using var client = _factory.CreateClient().WithBearer(TestJwt.Create(await api.GetUserIdAsync(Personas.Admin)));
        await client.GetAsync("/api/vehicles"); // warm-up (startup queries, first-request work)
        _recorder.Commands.Clear();

        var response = await client.GetAsync("/api/vehicles");

        response.EnsureSuccessStatusCode();
        var vehicleQueries = _recorder.Commands.Where(sql => sql.Contains("FROM vehicles")).ToList();
        var vehicleQuery = Assert.Single(vehicleQueries);
        Assert.Contains("vehicle_states", vehicleQuery);
        Assert.Contains("fleets", vehicleQuery);
    }

    private sealed class CommandRecorder : DbCommandInterceptor
    {
        public ConcurrentQueue<string> Commands { get; } = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Enqueue(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
