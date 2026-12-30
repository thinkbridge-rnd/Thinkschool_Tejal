using System.ComponentModel.DataAnnotations;

namespace Piece2.Outbox;

// Settings for OutboxRelay, bound from the "OutboxRelay" section.
public sealed class OutboxRelayOptions
{
    public const string SectionName = "OutboxRelay";

    // How long to wait after one check for pending messages before the next.
    [Range(1, 3600)]
    public int PollingIntervalSeconds { get; init; } = 5;

    // How many pending messages to load at a time. One check sends every pending message.
    [Range(1, 500)]
    public int BatchSize { get; init; } = 20;
}
