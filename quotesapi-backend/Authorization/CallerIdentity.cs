using System.Security.Claims;

namespace Piece2.Authorization;

// Reads permissions and a stable identity from an authenticated caller.
// Every claim remembers which token issuer produced it (Claim.Issuer), so each
// claim is trusted only when it comes from the issuer it belongs to:
//   Internal JWT (iss = Jwt:Issuer):  permissions in "scope", identity in "sub"
//   Entra JWT    (iss = Entra issuer): permissions in "roles", identity in "oid"
// Entra's "scp" (access_as_user) is deliberately never read here.
public sealed class CallerIdentity(string internalIssuer, IReadOnlyCollection<string> entraIssuers)
{
    public bool HasPermission(ClaimsPrincipal user, string permission) =>
        GetPermissions(user).Contains(permission);

    public IReadOnlySet<string> GetPermissions(ClaimsPrincipal user)
    {
        var permissions = new HashSet<string>(StringComparer.Ordinal);

        foreach (var claim in user.Claims)
        {
            // Internal: one "scope" claim, space-separated ("quotes.admin quotes.write").
            if (claim.Type == "scope" && IsInternal(claim))
            {
                permissions.UnionWith(
                    claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            }
            // Entra: one "roles" claim per assigned App Role.
            else if (claim.Type == "roles" && IsEntra(claim))
            {
                permissions.Add(claim.Value);
            }
        }

        return permissions;
    }

    // "internal:{sub}" or "entra:{oid}"; null when the caller has no trusted identity.
    public string? GetOwnerKey(ClaimsPrincipal user)
    {
        // The Internal scheme maps "sub" to ClaimTypes.NameIdentifier; accept either name.
        var internalId = user.Claims.FirstOrDefault(claim =>
            (claim.Type == ClaimTypes.NameIdentifier || claim.Type == "sub") &&
            IsInternal(claim));

        if (!string.IsNullOrWhiteSpace(internalId?.Value))
            return $"internal:{internalId.Value}";

        var entraId = user.Claims.FirstOrDefault(claim =>
            claim.Type == "oid" && IsEntra(claim));

        if (!string.IsNullOrWhiteSpace(entraId?.Value))
            return $"entra:{entraId.Value}";

        return null;
    }

    private bool IsInternal(Claim claim) =>
        string.Equals(claim.Issuer, internalIssuer, StringComparison.Ordinal);

    // Same case-insensitive comparison the Smart scheme selector uses.
    private bool IsEntra(Claim claim) =>
        entraIssuers.Contains(claim.Issuer, StringComparer.OrdinalIgnoreCase);
}
