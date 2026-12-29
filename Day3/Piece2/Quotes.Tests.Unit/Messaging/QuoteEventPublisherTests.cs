using System.Text.Json;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Piece2.Configuration;
using Piece2.Messaging;

namespace Quotes.Tests.Unit.Messaging;

public class QuoteEventPublisherTests
{
    private const string TopicName = "test-topic";

    private readonly ServiceBusSender _sender = Substitute.For<ServiceBusSender>();
    private readonly ServiceBusClient _client = Substitute.For<ServiceBusClient>();
    private readonly List<ServiceBusMessage> _sent = [];
    private readonly QuoteEventPublisher _publisher;

    public QuoteEventPublisherTests()
    {
        _client.CreateSender(TopicName).Returns(_sender);
        _sender.SendMessageAsync(Arg.Do<ServiceBusMessage>(_sent.Add), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        _publisher = new QuoteEventPublisher(
            _client, Options.Create(new ServiceBusOptions { TopicName = TopicName }));
    }

    [Fact]
    public async Task PublishAsync_Message_IsSentAsJsonWithItsMessageId()
    {
        // Arrange
        var quoteId = Guid.NewGuid();
        var message = QuoteCreatedMessage.Create(quoteId, "Søren \"K\" Kierkegaard");
        using var cts = new CancellationTokenSource();

        // Act
        await _publisher.PublishAsync(message, cts.Token);

        // Assert
        var sent = _sent.Should().ContainSingle().Subject;
        sent.MessageId.Should().Be($"quote-created:{quoteId}");
        sent.ContentType.Should().Be("application/json");
        sent.Body.ToObjectFromJson<QuoteCreatedMessage>().Should().Be(message);

        // The property names are part of the contract with consumers.
        using var json = JsonDocument.Parse(sent.Body);
        json.RootElement.EnumerateObject().Select(p => p.Name)
            .Should().BeEquivalentTo("MessageId", "QuoteId", "Author");
        await _sender.Received(1).SendMessageAsync(Arg.Any<ServiceBusMessage>(), cts.Token);
    }

    [Fact]
    public async Task PublishAsync_SameEventTwice_ReusesTheMessageIdAndTheTopicSender()
    {
        // Arrange
        var quoteId = Guid.NewGuid();

        // Act
        await _publisher.PublishAsync(
            QuoteCreatedMessage.Create(quoteId, "Ada Lovelace"), CancellationToken.None);
        await _publisher.PublishAsync(
            QuoteCreatedMessage.Create(quoteId, "Ada Lovelace"), CancellationToken.None);

        // Assert
        _sent.Should().HaveCount(2);
        _sent[0].MessageId.Should().Be(_sent[1].MessageId);
        _client.ReceivedCalls().Should().ContainSingle("the sender is created once");
        _client.Received(1).CreateSender(TopicName);
    }

    [Fact]
    public async Task PublishAsync_SendFails_ThrowsTheSameException()
    {
        // Arrange
        var failure = new ServiceBusException("Test failure", ServiceBusFailureReason.ServiceTimeout);
        _sender.SendMessageAsync(Arg.Any<ServiceBusMessage>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        // Act
        var act = () => _publisher.PublishAsync(
            QuoteCreatedMessage.Create(Guid.NewGuid(), "Ada Lovelace"), CancellationToken.None);

        // Assert
        (await act.Should().ThrowAsync<ServiceBusException>()).Which.Should().BeSameAs(failure);
    }

    [Fact]
    public async Task DisposeAsync_DisposesTheSenderButNotTheSharedClient()
    {
        // Act
        await _publisher.DisposeAsync();

        // Assert
        await _sender.Received(1).DisposeAsync();
        await _client.DidNotReceive().DisposeAsync();
    }
}
