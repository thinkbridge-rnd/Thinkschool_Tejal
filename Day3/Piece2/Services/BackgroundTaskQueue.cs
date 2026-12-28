using System.Threading.Channels;

namespace Piece2.Services;

// Held in memory only: work still queued when the process stops is lost.
public sealed class BackgroundTaskQueue : IBackgroundTaskQueue
{
    public const int Capacity = 100;

    private readonly Channel<Func<IServiceProvider, CancellationToken, Task>> _channel =
        Channel.CreateBounded<Func<IServiceProvider, CancellationToken, Task>>(
            new BoundedChannelOptions(Capacity)
            {
                // A full queue makes writers wait; the other modes drop work.
                FullMode = BoundedChannelFullMode.Wait,
                SingleWriter = false,
                SingleReader = true
            });

    public ValueTask EnqueueAsync(
        Func<IServiceProvider, CancellationToken, Task> workItem,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(workItem);

        return _channel.Writer.WriteAsync(workItem, ct);
    }

    public ValueTask<Func<IServiceProvider, CancellationToken, Task>> DequeueAsync(
        CancellationToken ct) =>
        _channel.Reader.ReadAsync(ct);
}
