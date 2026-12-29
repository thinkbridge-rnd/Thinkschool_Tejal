using Piece2.Models;

namespace Piece2.Messaging;

// Records who a new quote is attributed to.
public sealed class AuditQuoteCreatedHandler(IdempotentMessageProcessor processor)
{
    public const string Subscription = "audit";

    // Returns false when the message is a duplicate and nothing was saved.
    public Task<bool> HandleAsync(QuoteCreatedMessage message, CancellationToken ct) =>
        processor.ProcessAsync(
            Subscription,
            message.MessageId,
            (db, now) => db.QuoteAuditEntries.Add(
                new QuoteAuditEntry(message.QuoteId, message.Author, now)),
            ct);
}
