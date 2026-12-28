namespace Piece2.Services;

// First-in, first-out queue of work to run outside the HTTP request that created it.
//
// A work item runs after its request may have ended, so it must not capture request-scoped
// services (DbContext, repositories, HttpContext) or the request's CancellationToken.
// Capture plain values such as an id, and use the two arguments passed in when it runs:
//   IServiceProvider:  a scope created for this work item; resolve scoped services from it
//   CancellationToken: signals that the application is stopping
public interface IBackgroundTaskQueue
{
    // Waits while the queue is full. The token cancels only the enqueue, never the queued work.
    ValueTask EnqueueAsync(
        Func<IServiceProvider, CancellationToken, Task> workItem,
        CancellationToken ct);

    // Waits while the queue is empty. Only one caller may dequeue at a time.
    ValueTask<Func<IServiceProvider, CancellationToken, Task>> DequeueAsync(
        CancellationToken ct);
}
