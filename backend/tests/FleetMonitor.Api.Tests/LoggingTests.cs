using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Modules.Auth;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Tests;

[Collection("Api")]
public class LoggingTests(ApiFixture api)
{
    // Runs every path that handles a password or token through the real pipeline with the configured
    // log levels (appsettings.json, as in Production), records every log entry the app writes
    // (message, exception, state and scope values) and checks that no secret appears in any of them.
    [Fact]
    public async Task Passwords_tokens_and_token_hashes_never_reach_the_logs()
    {
        var logs = new CapturingLoggerProvider();
        await using var factory = new ApiFactory(api.ConnectionString,
            configureServices: s => s.AddSingleton<ILoggerProvider>(logs));
        var user = await api.CreateUserAsync(Roles.Operator, "Istanbul");
        using var client = factory.CreateClient();
        const string wrongPassword = "Wrong-Password-4711";
        const string passwordInBrokenJson = "Broken-Json-Password-0815";

        // Login: wrong password, malformed body, success.
        await client.PostAsJsonAsync("/api/auth/login", new { email = user.Email, password = wrongPassword });
        await client.PostAsync("/api/auth/login", new StringContent(
            $$"""{"email":"{{user.Email}}","password":"{{passwordInBrokenJson}}" """, Encoding.UTF8, "application/json"));
        var login = await ApiFixture.LoginAsync(client, user.Email!);

        // Bearer header: valid and tampered.
        await SendAsync(client, HttpMethod.Get, "/api/me", login.AccessToken);
        await SendAsync(client, HttpMethod.Get, "/api/me", login.AccessToken + "x");

        // SignalR negotiate with the token in the query string: valid and tampered.
        await client.PostAsync($"/hubs/vehicles/negotiate?negotiateVersion=1&access_token={login.AccessToken}", null);
        await client.PostAsync($"/hubs/vehicles/negotiate?negotiateVersion=1&access_token={login.AccessToken}x", null);

        // Refresh, then reuse the rotated token: the theft path, which does write a warning.
        var refreshed = (await (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken }))
            .Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken })).StatusCode);

        // Logout with the (now revoked) newest refresh token.
        var logout = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout")
        {
            Content = JsonContent.Create(new { refreshToken = refreshed.RefreshToken }),
        };
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        await client.SendAsync(logout);

        string[] secrets =
        [
            SeedData.DemoPassword, wrongPassword, passwordInBrokenJson,
            login.AccessToken, Signature(login.AccessToken), refreshed.AccessToken, Signature(refreshed.AccessToken),
            login.RefreshToken, RefreshTokenService.Hash(login.RefreshToken),
            refreshed.RefreshToken, RefreshTokenService.Hash(refreshed.RefreshToken),
        ];
        var entries = logs.Entries.ToArray();

        // The capture works and sees the warning from the reuse above (otherwise the test proves nothing).
        Assert.Contains(entries, e => e.Contains("Reuse of revoked refresh token"));
        foreach (var entry in entries)
        foreach (var secret in secrets)
            Assert.False(entry.Contains(secret, StringComparison.Ordinal), $"A log entry contains a secret: {entry}");
    }

    [Theory]
    [InlineData("Production", "json")]
    [InlineData("Development", "simple")]
    public async Task Console_logs_are_json_outside_Development(string environment, string formatter)
    {
        await using var factory = new ApiFactory(api.ConnectionString)
            .WithWebHostBuilder(b => b.UseEnvironment(environment));

        var console = factory.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;
        Assert.Equal(formatter, console.FormatterName);
        if (formatter == "json")
            Assert.True(factory.Services.GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>().CurrentValue.IncludeScopes);
    }

    [Fact]
    public void Records_that_carry_secrets_do_not_print_them()
    {
        Assert.DoesNotContain("pw-123", new LoginRequest("a@b.c", "pw-123").ToString());
        Assert.DoesNotContain("rt-123", new RefreshRequest("rt-123").ToString());
        Assert.DoesNotContain("rt-123", new LogoutRequest("rt-123").ToString());
        var response = new AuthResponse("at-123", "rt-123", 900, new AuthUserDto(Guid.Empty, "a@b.c", "A", "Admin")).ToString();
        Assert.DoesNotContain("at-123", response);
        Assert.DoesNotContain("rt-123", response);
    }

    private static string Signature(string jwt) => jwt[(jwt.LastIndexOf('.') + 1)..];

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string url, string bearer)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return client.SendAsync(request);
    }

    // Records each entry as text: level, category, formatted message, exception, plus every state and
    // scope value (scopes carry e.g. the request path and the trace id).
    private sealed class CapturingLoggerProvider : ILoggerProvider, ISupportExternalScope
    {
        private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public void Dispose() { }

        private static void AppendValues(StringBuilder text, object? state)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
                foreach (var (key, value) in values)
                    text.Append(' ').Append(key).Append('=').Append(value);
        }

        private sealed class Logger(CapturingLoggerProvider owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => owner._scopes.Push(state);

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var text = new StringBuilder($"{logLevel} {category}: {formatter(state, exception)} {exception}");
                AppendValues(text, state);
                owner._scopes.ForEachScope((scope, sb) =>
                {
                    sb.Append(" => ").Append(scope);
                    AppendValues(sb, scope);
                }, text);
                owner.Entries.Enqueue(text.ToString());
            }
        }
    }
}
