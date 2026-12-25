using Microsoft.AspNetCore.Authorization;

namespace Piece2.Authorization;

// "The caller must have this permission", e.g. new PermissionRequirement("quotes.write").
public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

// "The caller may read the protected quote list": any signed-in user (Internal or Entra),
// or an application whose token carries quotes.read.
public sealed record ProtectedReadRequirement : IAuthorizationRequirement;

public sealed class ProtectedReadHandler(CallerIdentity callerIdentity)
    : AuthorizationHandler<ProtectedReadRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ProtectedReadRequirement requirement)
    {
        if (callerIdentity.CanReadProtectedQuotes(context.User))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}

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
