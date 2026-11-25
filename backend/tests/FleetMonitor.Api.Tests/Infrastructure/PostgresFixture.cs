using Testcontainers.PostgreSql;

namespace FleetMonitor.Api.Tests.Infrastructure;

// One throwaway PostgreSQL container shared by every test class in the "Postgres" collection.
// Requires a running Docker daemon.
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

[CollectionDefinition("Postgres")]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>;
