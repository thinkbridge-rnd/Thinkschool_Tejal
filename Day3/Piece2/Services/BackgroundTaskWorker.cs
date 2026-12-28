namespace Piece2.Services;

// Runs queued work items one at a time, in order, each in its own dependency-injection scope.
//
// Shutdown does NOT drain the queue. When the application stops, the running item is asked to
// cancel through its token, and items still waiting in the in-memory queue are lost. Work that
// must survive a restart needs durable storage instead.
public sealed class BackgroundTaskWorker(
    IBackgroundTaskQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<BackgroundTaskWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Background task worker started");

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var workItem = await queue.DequeueAsync(stoppingToken);

                await RunAsync(workItem, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown, while waiting for an item or running one.
        }

        logger.LogInformation(
            "Background task worker stopped; work still queued is not run");
    }

    private async Task RunAsync(
        Func<IServiceProvider, CancellationToken, Task> workItem,
        CancellationToken stoppingToken)
    {
        try
        {
            // Async scope: also disposes services that only implement IAsyncDisposable.
            await using var scope = scopeFactory.CreateAsyncScope();

            await workItem(scope.ServiceProvider, stoppingToken);
        }
        // Cancellation counts as shutdown only when the application is stopping. Otherwise it is
        // a failure of this item (e.g. an HTTP timeout) and must not end the worker.
        catch (Exception ex) when (
            ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Background task failed; continuing with the next one");
        }
    }
}
