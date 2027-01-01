using Microsoft.Extensions.Logging;

namespace CrowdPulse.Modules.Notifications;

/// <summary>Development stand-in for email. The recipient is personal data, so it is not logged.</summary>
internal sealed class LoggingNotificationSender(ILogger<LoggingNotificationSender> logger) : INotificationSender
{
    public Task SendAsync(string recipient, string message, CancellationToken cancellationToken)
    {
        logger.LogInformation("Notification sent: {Message}", message);
        return Task.CompletedTask;
    }
}
