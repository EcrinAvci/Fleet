namespace FleetMonitor.Api.Infrastructure.Persistence.Entities;

// Only the SHA-256 hash of the token is stored. Revoked rows are kept until they expire
// so that reuse of an already-rotated token can be detected.
public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    // Set when the token was rotated: the token that replaced it.
    public Guid? ReplacedById { get; set; }
}
