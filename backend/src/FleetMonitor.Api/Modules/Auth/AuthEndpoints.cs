using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using FleetMonitor.Api.Modules.Access;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FleetMonitor.Api.Modules.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/login", Login).AllowAnonymous().RequireRateLimiting(AuthModule.LoginRateLimitPolicy);
        auth.MapPost("/refresh", Refresh).AllowAnonymous();
        auth.MapPost("/logout", Logout); // authenticated (fallback policy)

        app.MapGet("/api/me", Me);
        return app;
    }

    // Unknown email, wrong password, locked-out account and user without a role all get this
    // same response, so the endpoint does not reveal which accounts exist or are locked.
    private static ProblemHttpResult InvalidCredentials() =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid email or password.");

    // Hash of a random password, created on first use with the same hasher (same algorithm and
    // iteration count) as real users. Verifying against it costs the same as a real check and always fails.
    private static string? _dummyPasswordHash;
    private static readonly AppUser DummyUser = new() { DisplayName = "" };

    private static void VerifyDummyPassword(IPasswordHasher<AppUser> hasher, string password)
    {
        _dummyPasswordHash ??= hasher.HashPassword(DummyUser, Guid.NewGuid().ToString());
        hasher.VerifyHashedPassword(DummyUser, _dummyPasswordHash, password);
    }

    private static ProblemHttpResult InvalidRefreshToken() =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid or expired refresh token.");

    private static async Task<Results<Ok<AuthResponse>, ProblemHttpResult, ValidationProblem>> Login(
        LoginRequest request,
        UserManager<AppUser> users,
        SignInManager<AppUser> signIn,
        IPasswordHasher<AppUser> passwordHasher,
        IAccessService access,
        AccessTokenService accessTokens,
        RefreshTokenService refreshTokens,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["credentials"] = ["Email and password are required."],
            });

        // Every failure path below verifies exactly one password hash, so the response time does not
        // reveal whether the email exists or the account is locked.
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null)
        {
            VerifyDummyPassword(passwordHasher, request.Password);
            return InvalidCredentials();
        }

        // Checked here rather than through the sign-in result: Identity skips the password
        // check for locked-out accounts, which would make them answer faster.
        if (await users.IsLockedOutAsync(user))
        {
            VerifyDummyPassword(passwordHasher, request.Password);
            loggerFactory.CreateLogger("Auth").LogWarning("Login rejected for locked-out user {UserId}", user.Id);
            return InvalidCredentials();
        }

        // Verifies the password, counts failures and locks the account after 5 (IdentityOptions.Lockout).
        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
            return InvalidCredentials();

        // A user without a role has already paid for the real password check above.
        var userAccess = await access.GetUserAccessAsync(user.Id, ct);
        if (userAccess is null)
            return InvalidCredentials();

        var refreshToken = await refreshTokens.IssueAsync(user.Id, ct);
        return TypedResults.Ok(CreateResponse(user, userAccess, accessTokens, refreshToken));
    }

    private static async Task<Results<Ok<AuthResponse>, ProblemHttpResult>> Refresh(
        RefreshRequest request,
        AppDbContext db,
        IAccessService access,
        AccessTokenService accessTokens,
        RefreshTokenService refreshTokens,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(request.RefreshToken))
            return InvalidRefreshToken();

        var rotated = await refreshTokens.RotateAsync(request.RefreshToken, ct);
        if (rotated is null)
            return InvalidRefreshToken();

        var (userId, newRefreshToken) = rotated.Value;
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        var userAccess = await access.GetUserAccessAsync(userId, ct);
        if (user is null || userAccess is null)
        {
            // The user lost its role in the meantime: end all of its sessions.
            await refreshTokens.RevokeAllAsync(userId, ct);
            return InvalidRefreshToken();
        }

        return TypedResults.Ok(CreateResponse(user, userAccess, accessTokens, newRefreshToken));
    }

    private static async Task<NoContent> Logout(
        LogoutRequest request,
        HttpContext http,
        RefreshTokenService refreshTokens,
        CancellationToken ct)
    {
        var userId = http.User.GetUserId();
        if (userId is not null && !string.IsNullOrEmpty(request.RefreshToken))
            await refreshTokens.RevokeAsync(request.RefreshToken, userId.Value, ct);

        // Always 204: logout is idempotent and does not reveal whether the token was valid.
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<MeResponse>, UnauthorizedHttpResult>> Me(
        HttpContext http,
        AppDbContext db,
        IAccessService access,
        CancellationToken ct)
    {
        var userId = http.User.GetUserId();
        if (userId is null)
            return TypedResults.Unauthorized();

        var userAccess = await access.GetUserAccessAsync(userId.Value, ct);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (userAccess is null || user is null)
            return TypedResults.Unauthorized();

        // Fleets = visible fleets (all fleets for an Admin).
        return TypedResults.Ok(new MeResponse(user.Id, user.Email!, user.DisplayName, userAccess.Role, userAccess.Fleets));
    }

    private static AuthResponse CreateResponse(AppUser user, UserAccess userAccess, AccessTokenService accessTokens, string refreshToken) =>
        new(
            AccessToken: accessTokens.Create(user, userAccess.Role),
            RefreshToken: refreshToken,
            ExpiresIn: (int)accessTokens.Lifetime.TotalSeconds,
            User: new AuthUserDto(user.Id, user.Email!, user.DisplayName, userAccess.Role));
}
