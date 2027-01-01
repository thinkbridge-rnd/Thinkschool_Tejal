namespace CrowdPulse.Modules.Notifications;

public interface INotificationSender
{
    Task SendAsync(string recipient, string message, CancellationToken cancellationToken);
}
