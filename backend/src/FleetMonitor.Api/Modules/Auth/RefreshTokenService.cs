using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using FleetMonitor.Api.Infrastructure.Persistence;
using FleetMonitor.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FleetMonitor.Api.Modules.Auth;

// Opaque refresh tokens: 32 random bytes, only the SHA-256 hash is stored.
// Every refresh rotates the token. Presenting a token that was already rotated or revoked is
// treated as theft: all of that user's tokens are revoked (every session has to log in again).
public sealed class RefreshTokenService(
    AppDbContext db,
    IOptions<JwtOptions> options,
    TimeProvider clock,
    ILogger<RefreshTokenService> logger)
{
    private readonly JwtOptions _options = options.Value;

    public async Task<string> IssueAsync(Guid userId, CancellationToken ct)
    {
        var (entity, rawToken) = NewToken(userId);
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return rawToken;
    }

    // Returns the user id and the new raw token, or null if the token is unknown, expired, revoked or reused.
    public async Task<(Guid UserId, string NewToken)?> RotateAsync(string rawToken, CancellationToken ct)
    {
        var now = Now();
        var hash = Hash(rawToken);
        var existing = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (existing is null)
            return null;

        if (existing.RevokedAt is not null)
        {
            logger.LogWarning("Reuse of revoked refresh token {TokenId} for user {UserId}; revoking all of the user's tokens", existing.Id, existing.UserId);
            await RevokeAllAsync(existing.UserId, ct);
            return null;
        }

        if (existing.ExpiresAt <= now)
            return null;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Insert the replacement first so ReplacedById can reference it.
        var (replacement, newRawToken) = NewToken(existing.UserId);
        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(ct);

        // Claim the old token atomically. If two requests race with the same token, only one
        // UPDATE matches "revoked_at IS NULL"; the loser is handled exactly like reuse.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == existing.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.ReplacedById, replacement.Id), ct);

        if (claimed == 0)
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            logger.LogWarning("Concurrent reuse of refresh token {TokenId} for user {UserId}; revoking all of the user's tokens", existing.Id, existing.UserId);
            await RevokeAllAsync(existing.UserId, ct);
            return null;
        }

        await transaction.CommitAsync(ct);
        return (existing.UserId, newRawToken);
    }

    // Logout: revokes the token only if it belongs to the calling user. Idempotent.
    public Task RevokeAsync(string rawToken, Guid userId, CancellationToken ct)
    {
        var hash = Hash(rawToken);
        return db.RefreshTokens
            .Where(t => t.TokenHash == hash && t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, Now()), ct);
    }

    public Task RevokeAllAsync(Guid userId, CancellationToken ct)
    {
        var now = Now();
        return db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    // SHA-256 without salt is enough here: the input is 256 bits of randomness, not a password.
    public static string Hash(string rawToken) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

    private (RefreshToken Entity, string RawToken) NewToken(Guid userId)
    {
        var now = Now();
        var rawToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var entity = new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = Hash(rawToken),
            CreatedAt = now,
            ExpiresAt = now.AddDays(_options.RefreshTokenDays),
        };
        return (entity, rawToken);
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
