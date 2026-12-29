using System.ComponentModel.DataAnnotations;

namespace Piece2.Configuration;

// Settings for Azure Service Bus, bound from the "ServiceBus" section. There is no key or
// connection string: the app signs in with its own identity (see AddInfrastructure).
public sealed class ServiceBusOptions : IValidatableObject
{
    public const string SectionName = "ServiceBus";

    // Host name only, e.g. <namespace>.servicebus.windows.net. Blank turns Service Bus off.
    public string FullyQualifiedNamespace { get; init; } = string.Empty;

    [Required]
    public string TopicName { get; init; } = string.Empty;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(FullyQualifiedNamespace);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // The message never includes the value: a connection string pasted here would hold a key.
        if (IsEnabled && !IsHostName(FullyQualifiedNamespace))
            yield return new ValidationResult(
                $"'{SectionName}:{nameof(FullyQualifiedNamespace)}' must be a host name such as " +
                "<namespace>.servicebus.windows.net, without a scheme, port or path.",
                [nameof(FullyQualifiedNamespace)]);
    }

    private static bool IsHostName(string value) =>
        Uri.CheckHostName(value) == UriHostNameType.Dns && value.Contains('.');
}
