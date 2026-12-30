using FluentAssertions;
using Piece2.Messaging;
using Piece2.Outbox;

namespace Quotes.Tests.Unit.Outbox;

public class OutboxMessageTests
{
    [Fact]
    public void ForQuoteCreated_Payload_IsTheJsonThatThePublisherSends()
    {
        // Arrange
        var quoteId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var message = QuoteCreatedMessage.Create(quoteId, "Ada Lovelace");

        // Act
        var payload = OutboxMessage.ForQuoteCreated(message, DateTime.UnixEpoch).Payload;

        // Assert: exact names, because the consumer's deserializer is case-sensitive.
        payload.Should().Be(
            $$"""{"MessageId":"quote-created:{{quoteId}}","QuoteId":"{{quoteId}}","Author":"Ada Lovelace"}""");
        payload.Should().Be(BinaryData.FromObjectAsJson(message).ToString());
    }
}
