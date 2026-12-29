using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;
using Piece2.Configuration;

namespace Piece2.Messaging;

// Reads both subscriptions of the quote events topic, each with its own processor and handler.
// Every processor handles up to MaxConcurrentCalls messages at once, and every running instance
// of the app competes for the same messages, so a handler must be idempotent.
//
// A processor keeps running after an error and retries by itself; every error reaches
// LogProcessorErrorAsync.
public sealed class QuoteEventConsumer : IHostedService, IAsyncDisposable
{
    public const int MaxConcurrentCalls = 2;

    // Longer than the subscriptions' one-minute lock, so a slow database retry keeps its message.
    // A handler that hangs loses the message after this time, and another worker gets it.
    public static readonly TimeSpan MaxLockRenewal = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<QuoteEventConsumer> _logger;
    private readonly ServiceBusProcessor[] _processors;

    public QuoteEventConsumer(
        ServiceBusClient client,
        IOptions<ServiceBusOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<QuoteEventConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;

        var topicName = options.Value.TopicName;

        _processors =
        [
            CreateProcessor(client, topicName, AuditQuoteCreatedHandler.Subscription,
                (services, message, ct) =>
                    services.GetRequiredService<AuditQuoteCreatedHandler>().HandleAsync(message, ct)),
            CreateProcessor(client, topicName, NotificationQuoteCreatedHandler.Subscription,
                (services, message, ct) =>
                    services.GetRequiredService<NotificationQuoteCreatedHandler>().HandleAsync(message, ct))
        ];
    }

    // Returns without waiting for a connection: the app also starts while the broker is down.
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_processors.Select(p => p.StartProcessingAsync(cancellationToken)));

        _logger.LogInformation("Quote event consumer started");
    }

    // Stops receiving, cancels the running handlers and waits for them to end.
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_processors.Select(p => p.StopProcessingAsync(cancellationToken)));

        _logger.LogInformation("Quote event consumer stopped");
    }

    // The shared client is not disposed here; the container owns it.
    public async ValueTask DisposeAsync() =>
        await Task.WhenAll(_processors.Select(p => p.DisposeAsync().AsTask()));

    private ServiceBusProcessor CreateProcessor(
        ServiceBusClient client,
        string topicName,
        string subscription,
        Func<IServiceProvider, QuoteCreatedMessage, CancellationToken, Task<bool>> handle)
    {
        var processor = client.CreateProcessor(topicName, subscription, new ServiceBusProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCalls = MaxConcurrentCalls,
            MaxAutoLockRenewalDuration = MaxLockRenewal
        });

        processor.ProcessMessageAsync += args => ProcessMessageAsync(args, subscription, handle);
        processor.ProcessErrorAsync += args => LogProcessorErrorAsync(args, subscription);

        return processor;
    }

    // An exception must leave this method: the processor then abandons the message, and the broker
    // delivers it again until the subscription's MaxDeliveryCount moves it to the dead-letter queue.
    private async Task ProcessMessageAsync(
        ProcessMessageEventArgs args,
        string subscription,
        Func<IServiceProvider, QuoteCreatedMessage, CancellationToken, Task<bool>> handle)
    {
        var received = args.Message;

        try
        {
            var (message, invalidReason) = Read(received);

            if (message is null)
            {
                // Another attempt would read the same content, so do not retry.
                await args.DeadLetterMessageAsync(
                    received, "InvalidMessage", invalidReason, CancellationToken.None);

                _logger.LogError(
                    "Dead-lettered message {MessageId} from {Subscription}: {Reason}",
                    received.MessageId, subscription, invalidReason);

                return;
            }

            bool isNew;

            await using (var scope = _scopeFactory.CreateAsyncScope())
                isNew = await handle(scope.ServiceProvider, message, args.CancellationToken);

            // The work is saved, so complete the message even when the app is stopping. If this
            // fails, the message comes back and is recognised as a duplicate.
            await args.CompleteMessageAsync(received, CancellationToken.None);

            _logger.LogInformation(
                "Completed message {MessageId} from {Subscription} (duplicate: {IsDuplicate})",
                received.MessageId, subscription, !isNew);
        }
        catch (Exception)
        {
            // The exception itself is logged by LogProcessorErrorAsync, which has no message id.
            _logger.LogWarning(
                "Message {MessageId} from {Subscription} was not completed on delivery {DeliveryCount}",
                received.MessageId, subscription, received.DeliveryCount);

            throw;
        }
    }

    private Task LogProcessorErrorAsync(ProcessErrorEventArgs args, string subscription)
    {
        _logger.LogError(
            args.Exception,
            "Service Bus processor error for {Subscription} during {ErrorSource}",
            subscription, args.ErrorSource);

        return Task.CompletedTask;
    }

    // Returns either the message or the reason it can never be processed. The reason must not
    // contain the body, which comes from outside.
    private static (QuoteCreatedMessage? Message, string? InvalidReason) Read(
        ServiceBusReceivedMessage received)
    {
        QuoteCreatedMessage? message;

        try
        {
            message = received.Body.ToObjectFromJson<QuoteCreatedMessage>();
        }
        catch (JsonException)
        {
            return (null, "The body is not a valid QuoteCreatedMessage.");
        }

        if (message is null ||
            string.IsNullOrWhiteSpace(message.MessageId) ||
            message.QuoteId == Guid.Empty ||
            string.IsNullOrWhiteSpace(message.Author))
            return (null, "The body lacks a MessageId, QuoteId or Author.");

        // Deduplication uses this id, so it must be the one the broker knows the message by.
        if (message.MessageId != received.MessageId)
            return (null, "The MessageId in the body differs from the broker's MessageId.");

        return (message, null);
    }
}
