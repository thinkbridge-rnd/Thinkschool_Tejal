using System.ComponentModel.DataAnnotations;

namespace Piece2.Configuration;

// Settings for the Internal JWT scheme, bound from the "Jwt" section.
// Non-secret values have defaults in appsettings.json; SecretKey never does:
// set it with user secrets locally and an environment variable (Key Vault reference) in Azure.
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    // Base64-encoded 32-byte HMAC-SHA256 key. Secret: never put it in appsettings*.json.
    [Required]
    public string SecretKey { get; init; } = string.Empty;

    [Required]
    public string Issuer { get; init; } = string.Empty;

    [Required]
    public string Audience { get; init; } = string.Empty;

    // Kept as minutes so the existing "Jwt:AccessTokenExpiryMinutes" key keeps working.
    public int AccessTokenExpiryMinutes { get; init; } = 15;

    public TimeSpan AccessTokenLifetime => TimeSpan.FromMinutes(AccessTokenExpiryMinutes);
}
