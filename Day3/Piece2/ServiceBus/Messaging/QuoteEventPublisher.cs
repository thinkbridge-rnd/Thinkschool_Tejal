using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;
using Piece2.Configuration;

namespace Piece2.Messaging;

// Register as a singleton: one sender is reused for every message. The container disposes the
// sender through this class, and the shared client separately.
public sealed class QuoteEventPublisher(
    ServiceBusClient client,
    IOptions<ServiceBusOptions> options) : IQuoteEventPublisher, IAsyncDisposable
{
    private readonly ServiceBusSender _sender = client.CreateSender(options.Value.TopicName);

    public Task PublishAsync(QuoteCreatedMessage message, CancellationToken ct) =>
        _sender.SendMessageAsync(
            new ServiceBusMessage(BinaryData.FromObjectAsJson(message))
            {
                MessageId = message.MessageId,
                ContentType = "application/json"
            },
            ct);

    public ValueTask DisposeAsync() => _sender.DisposeAsync();
}
