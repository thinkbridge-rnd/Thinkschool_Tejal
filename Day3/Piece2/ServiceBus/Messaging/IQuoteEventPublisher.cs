namespace Piece2.Messaging;

// Registered only when Service Bus is configured.
public interface IQuoteEventPublisher
{
    // Throws when the message could not be sent.
    Task PublishAsync(QuoteCreatedMessage message, CancellationToken ct);
}
