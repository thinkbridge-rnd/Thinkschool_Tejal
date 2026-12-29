using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Piece2.Data;
using Piece2.Models;
using Piece2.Services;

namespace Piece2.Messaging;

// Applies a message's database changes at most once per subscription.
// Use a new dependency-injection scope (and so a new DbContext) for each delivery.
public sealed class IdempotentMessageProcessor(QuotesDbContext db, IClock clock)
{
    // Returns false when the message was already processed, and throws when processing failed.
    // applyChanges must only add changes to the context; it must not save them.
    public async Task<bool> ProcessAsync(
        string subscription,
        string messageId,
        Action<QuotesDbContext, DateTime> applyChanges,
        CancellationToken ct)
    {
        // Without a real id, unrelated messages would be treated as duplicates of each other.
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        if (await IsProcessedAsync(subscription, messageId, ct))
            return false;

        var now = clock.UtcNow.UtcDateTime;
        db.ProcessedMessages.Add(new ProcessedMessage(subscription, messageId, now));
        applyChanges(db, now);

        try
        {
            // One SaveChanges is one transaction: the record and the changes are saved together
            // or not at all.
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (IsUniqueKeyViolation(ex))
        {
            // Everything was rolled back. If another delivery saved this message between the check
            // and the save, this one is a duplicate. Otherwise a different unique key was violated,
            // which is a real failure.
            db.ChangeTracker.Clear();

            if (await IsProcessedAsync(subscription, messageId, ct))
                return false;

            throw;
        }
    }

    private Task<bool> IsProcessedAsync(
        string subscription, string messageId, CancellationToken ct) =>
        db.ProcessedMessages.AnyAsync(
            message => message.Subscription == subscription && message.MessageId == messageId, ct);

    private static bool IsUniqueKeyViolation(DbUpdateException exception) =>
        exception.InnerException switch
        {
            // SQLITE_CONSTRAINT_PRIMARYKEY, SQLITE_CONSTRAINT_UNIQUE
            SqliteException sqlite => sqlite.SqliteExtendedErrorCode is 1555 or 2067,
            // Primary key or unique constraint, unique index
            SqlException sqlServer => sqlServer.Number is 2627 or 2601,
            _ => false
        };
}
