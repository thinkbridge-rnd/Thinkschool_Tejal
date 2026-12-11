using Microsoft.AspNetCore.Authorization;
using Piece2.Models;

namespace Piece2.Authorization;

// "The caller may modify this specific quote." Checked with
// IAuthorizationService.AuthorizeAsync(user, quote, Policies.QuoteOwnerOrAdmin).
public sealed class QuoteOwnerOrAdminRequirement : IAuthorizationRequirement;

public sealed class QuoteOwnerOrAdminHandler(CallerIdentity callerIdentity)
    : AuthorizationHandler<QuoteOwnerOrAdminRequirement, Quote>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        QuoteOwnerOrAdminRequirement requirement,
        Quote quote)
    {
        // 1. Admins may modify any quote, including quotes without a creator.
        if (callerIdentity.HasPermission(context.User, Permissions.QuotesAdmin))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        // 2. Everyone else only their own quotes. A null CreatedBy never matches.
        var ownerKey = callerIdentity.GetOwnerKey(context.User);

        if (ownerKey is not null &&
            quote.CreatedBy is not null &&
            string.Equals(ownerKey, quote.CreatedBy, StringComparison.Ordinal))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
