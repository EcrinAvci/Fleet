using System.Net.Sockets;
using FleetMonitor.Api.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace FleetMonitor.Api.Tests;

// The startup retry of DatabaseInitializer, on a fake clock (no database, no real waiting).
// The two real-world paths (database comes back / never comes back) were checked against the compose stack.
public class DatabaseStartupRetryTests
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

    private static Exception HostNotFound() =>
        new NpgsqlException("Name or service not known", new SocketException((int)SocketError.HostNotFound));

    // Advances the fake clock one second at a time until the retry loop finishes.
    private static async Task RunAsync(Task task, FakeTimeProvider clock)
    {
        while (!task.IsCompleted)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1);
        }
        await task;
    }

    [Fact]
    public async Task Transient_errors_are_retried_until_the_database_answers()
    {
        var clock = new FakeTimeProvider();
        var calls = 0;
        Task Action() => ++calls < 4 ? Task.FromException(HostNotFound()) : Task.CompletedTask;

        await RunAsync(DatabaseInitializer.RetryTransientAsync(Action, Window, clock, NullLogger.Instance, default), clock);

        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task Gives_up_with_the_last_error_when_the_window_has_passed()
    {
        var clock = new FakeTimeProvider();
        var start = clock.GetUtcNow();
        var calls = 0;
        Task Action() { calls++; return Task.FromException(HostNotFound()); }

        await Assert.ThrowsAsync<NpgsqlException>(() =>
            RunAsync(DatabaseInitializer.RetryTransientAsync(Action, Window, clock, NullLogger.Instance, default), clock));

        // Waits 1, 2, 4, 8, 10, 10, 10, 10 s (55 s); one more 10 s wait would pass the 60 s window.
        Assert.Equal(9, calls);
        Assert.Equal(TimeSpan.FromSeconds(55), clock.GetUtcNow() - start);
    }

    [Fact]
    public async Task Non_transient_errors_are_not_retried()
    {
        var clock = new FakeTimeProvider();
        var calls = 0;
        Task Action() { calls++; return Task.FromException(new InvalidOperationException("migration failed")); }

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DatabaseInitializer.RetryTransientAsync(Action, Window, clock, NullLogger.Instance, default));

        Assert.Equal(1, calls);
    }
}
