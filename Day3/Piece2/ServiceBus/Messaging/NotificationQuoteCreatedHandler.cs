using Piece2.Models;

namespace Piece2.Messaging;

// Simulated: stores the notification instead of sending it.
public sealed class NotificationQuoteCreatedHandler(IdempotentMessageProcessor processor)
{
    public const string Subscription = "notifications";

    // Returns false when the message is a duplicate and nothing was saved.
    public Task<bool> HandleAsync(QuoteCreatedMessage message, CancellationToken ct) =>
        processor.ProcessAsync(
            Subscription,
            message.MessageId,
            (db, now) => db.QuoteNotifications.Add(
                new QuoteNotification(
                    message.QuoteId, $"New quote by {message.Author}", now)),
            ct);
}
