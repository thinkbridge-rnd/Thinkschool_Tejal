using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Piece2.Data;
using Piece2.Messaging;
using Piece2.Services;

namespace Piece2.Outbox;

// Publishes pending outbox messages, oldest first, and records when each one was sent.
//
// Delivery is at least once. A message is sent again when the app stops, or the database fails,
// between sending it and saving SentAt, and when two instances of the app read the same pending
// message. Every copy has the same MessageId, which the consumer uses to skip duplicates.
public sealed class OutboxRelay(
    IServiceScopeFactory scopeFactory,
    IQuoteEventPublisher publisher,
    IClock clock,
    IOptions<OutboxRelayOptions> options,
    ILogger<OutboxRelay> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Outbox relay started");

        var pollingInterval = TimeSpan.FromSeconds(options.Value.PollingIntervalSeconds);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await TryRelayPendingAsync(stoppingToken);
                await Task.Delay(pollingInterval, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown, while waiting or while sending a message.
        }

        logger.LogInformation("Outbox relay stopped");
    }

    private async Task TryRelayPendingAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RelayPendingAsync(stoppingToken);
        }
        // For example, the database is unavailable. Cancellation counts as shutdown only when the
        // application is stopping.
        catch (Exception ex) when (
            ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Outbox relay could not process pending messages; it will try again");
        }
    }

    private async Task RelayPendingAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var batchSize = options.Value.BatchSize;
        var failed = 0;
        List<OutboxMessage> batch;

        do
        {
            // Sent messages leave this query and failed ones stay at its start. Skipping those lets
            // newer messages through; the next check tries the failed ones again.
            batch = await db.OutboxMessages
                .AsNoTracking()
                .Where(message => message.SentAt == null)
                .OrderBy(message => message.CreatedAt)
                .ThenBy(message => message.Id)
                .Skip(failed)
                .Take(batchSize)
                .ToListAsync(stoppingToken);

            foreach (var message in batch)
            {
                if (!await TryPublishAsync(message, stoppingToken))
                {
                    failed++;
                    continue;
                }

                var sentAt = clock.UtcNow.UtcDateTime;

                // The message is sent, so record that even when the app is stopping.
                await db.OutboxMessages
                    .Where(row => row.Id == message.Id && row.SentAt == null)
                    .ExecuteUpdateAsync(
                        row => row.SetProperty(m => m.SentAt, sentAt), CancellationToken.None);
            }
        }
        while (batch.Count == batchSize);
    }

    // Returns false when the message was not sent and must stay pending.
    private async Task<bool> TryPublishAsync(OutboxMessage outboxMessage, CancellationToken stoppingToken)
    {
        var message = Read(outboxMessage);

        if (message is null)
        {
            // The payload is not logged: it holds user input.
            logger.LogError(
                "Outbox message {OutboxMessageId} of type {Type} is not a valid QuoteCreated message",
                outboxMessage.Id, outboxMessage.Type);

            return false;
        }

        try
        {
            await publisher.PublishAsync(message, stoppingToken);
        }
        catch (Exception ex) when (
            ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(
                ex, "Outbox message {OutboxMessageId} was not published; it will be tried again",
                outboxMessage.Id);

            return false;
        }

        logger.LogInformation(
            "Published outbox message {OutboxMessageId} as {MessageId}",
            outboxMessage.Id, message.MessageId);

        return true;
    }

    private static QuoteCreatedMessage? Read(OutboxMessage outboxMessage)
    {
        if (outboxMessage.Type != OutboxMessage.QuoteCreatedType)
            return null;

        try
        {
            var message = JsonSerializer.Deserialize<QuoteCreatedMessage>(outboxMessage.Payload);

            // Missing properties are read as null, and the broker needs the id.
            return string.IsNullOrWhiteSpace(message?.MessageId) ? null : message;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
