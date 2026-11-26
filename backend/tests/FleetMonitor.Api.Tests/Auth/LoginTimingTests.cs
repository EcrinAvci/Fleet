using System.Net;
using System.Net.Http.Json;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Access;
using FleetMonitor.Api.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace FleetMonitor.Api.Tests.Auth;

// Not a timing test: it proves that every failed login runs exactly one password-hash verification,
// which is what makes the failure paths cost the same.
[Collection("Api")]
public class LoginTimingTests(ApiFixture api) : IAsyncLifetime
{
    private readonly CountingPasswordHasher _hasher = new();
    private ApiFactory _factory = null!;

    public Task InitializeAsync()
    {
        _factory = new ApiFactory(api.ConnectionString,
            configureServices: s => s.AddSingleton<IPasswordHasher<AppUser>>(_hasher));
        return Task.CompletedTask;
    }

    public Task DisposeAsync() => _factory.DisposeAsync().AsTask();

    private async Task<int> CountVerificationsDuringLoginAsync(string email, string password)
    {
        using var client = _factory.CreateClient();
        var before = _hasher.VerifyCount;

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        return _hasher.VerifyCount - before;
    }

    [Fact]
    public async Task Unknown_email_verifies_a_dummy_hash()
    {
        Assert.Equal(1, await CountVerificationsDuringLoginAsync("nobody@demo.local", "whatever"));
    }

    [Fact]
    public async Task Wrong_password_verifies_one_hash()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");

        Assert.Equal(1, await CountVerificationsDuringLoginAsync(user.Email!, "wrong"));
    }

    [Fact]
    public async Task Locked_out_account_verifies_a_dummy_hash()
    {
        var user = await api.CreateUserAsync(Roles.Viewer, "Ankara");
        await using (var scope = api.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            await users.SetLockoutEndDateAsync((await users.FindByIdAsync(user.Id.ToString()))!, DateTimeOffset.UtcNow.AddMinutes(5));
        }

        Assert.Equal(1, await CountVerificationsDuringLoginAsync(user.Email!, "Demo123!"));
    }

    [Fact]
    public async Task User_without_role_verifies_one_hash()
    {
        var user = await api.CreateUserAsync(role: null);

        Assert.Equal(1, await CountVerificationsDuringLoginAsync(user.Email!, "Demo123!"));
    }

    // Real hasher (same algorithm and iteration count as production) that counts verifications.
    private sealed class CountingPasswordHasher : IPasswordHasher<AppUser>
    {
        private readonly PasswordHasher<AppUser> _inner = new();
        private int _verifyCount;

        public int VerifyCount => Volatile.Read(ref _verifyCount);

        public string HashPassword(AppUser user, string password) => _inner.HashPassword(user, password);

        public PasswordVerificationResult VerifyHashedPassword(AppUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verifyCount);
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
