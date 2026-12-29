namespace Piece2.Models;

// Marks a message as handled by one subscription. The key is (Subscription, MessageId), because
// every subscription receives its own copy of a message with the same id.
public sealed class ProcessedMessage(string subscription, string messageId, DateTime processedAt)
{
    public string Subscription { get; private set; } = subscription;

    public string MessageId { get; private set; } = messageId;

    // UTC.
    public DateTime ProcessedAt { get; private set; } = processedAt;
}
