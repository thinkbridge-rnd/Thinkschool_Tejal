using System.Security.Claims;
using Piece2.Models;

namespace Piece2.Authorization;

// Reads permissions and a stable identity from an authenticated caller.
// Every claim remembers which token issuer produced it (Claim.Issuer), so each
// claim is trusted only when it comes from the issuer it belongs to:
//   Internal JWT (iss = Jwt:Issuer):  permissions in "scope", identity in "sub"
//   Entra JWT    (iss = Entra issuer): permissions in "roles", identity in "oid"
// Entra's "scp" (access_as_user) is never a permission; it only tells users from applications.
// An application (Managed Identity) can hold quotes.read and nothing else, whatever roles it was given.
public sealed class CallerIdentity(string internalIssuer, IReadOnlyCollection<string> entraIssuers)
{
    // Entra marks application tokens with idtyp=app (an optional claim that must be enabled on
    // the app registration). A missing scp alone is not enough: ID tokens have no scp either.
    public static bool IsAppOnly(ClaimsPrincipal user) =>
        user.HasClaim("idtyp", "app") && !user.HasClaim(claim => claim.Type == "scp");

    // Users need no permission to read, only a trusted identity. Applications need quotes.read.
    public bool CanReadProtectedQuotes(ClaimsPrincipal user) =>
        IsAppOnly(user)
            ? HasPermission(user, Permissions.QuotesRead)
            : GetOwnerKey(user) is not null;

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

        if (IsAppOnly(user))
            permissions.IntersectWith([Permissions.QuotesRead]);

        return permissions;
    }

    // "internal:{sub}" or "entra:{oid}"; null when the caller has no trusted identity
    // or is an application, which can never own anything.
    public string? GetOwnerKey(ClaimsPrincipal user)
    {
        if (IsAppOnly(user))
            return null;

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
