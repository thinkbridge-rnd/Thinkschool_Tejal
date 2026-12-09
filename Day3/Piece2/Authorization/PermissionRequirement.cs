using Microsoft.AspNetCore.Authorization;

namespace Piece2.Authorization;

// "The caller must have this permission", e.g. new PermissionRequirement("quotes.write").
public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

public sealed class PermissionHandler(CallerIdentity callerIdentity)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        PermissionRequirement requirement)
    {
        if (callerIdentity.HasPermission(context.User, requirement.Permission))
            context.Succeed(requirement);

        // Not calling Succeed means "not allowed": the request ends as 403 (or 401 without a token).
        return Task.CompletedTask;
    }
}
