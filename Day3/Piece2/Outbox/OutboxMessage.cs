using System.Text.Json;
using Piece2.Messaging;

namespace Piece2.Outbox;

public sealed class OutboxMessage
{
    public const string QuoteCreatedType = "QuoteCreated";

    public Guid Id { get; set; }

    public string Type { get; set; } = string.Empty;

    public string Payload { get; set; } = string.Empty;

    // UTC time the message was written to the outbox.
    public DateTime CreatedAt { get; set; }

    // UTC time the message was sent. Null while it is still pending.
    public DateTime? SentAt { get; set; }

    // createdAt is UTC. The payload uses the default JSON options, like QuoteEventPublisher: the
    // consumer matches property names exactly, so camelCase would make the message unreadable.
    public static OutboxMessage ForQuoteCreated(QuoteCreatedMessage message, DateTime createdAt) =>
        new()
        {
            Id = Guid.NewGuid(),
            Type = QuoteCreatedType,
            Payload = JsonSerializer.Serialize(message),
            CreatedAt = createdAt
        };
}
