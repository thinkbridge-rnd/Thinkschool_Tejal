using Piece2.Models;

namespace Piece2.Authorization;

// Policy names used with RequireAuthorization(...) and IAuthorizationService.
public static class Policies
{
    public const string QuotesWrite = Permissions.QuotesWrite;          // "quotes.write"
    public const string QuotesAdmin = Permissions.QuotesAdmin;          // "quotes.admin"
    public const string QuotesProtectedRead = "QuotesProtectedRead";   // any user, or an app with quotes.read
    public const string QuoteOwnerOrAdmin = "QuoteOwnerOrAdmin";       // resource-based (needs the Quote)
}
