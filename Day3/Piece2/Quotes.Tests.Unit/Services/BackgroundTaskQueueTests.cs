using FluentAssertions;
using Piece2.Services;

namespace Quotes.Tests.Unit.Services;

public class BackgroundTaskQueueTests
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly BackgroundTaskQueue _queue = new();

    // Each call returns a new delegate instance, so items can be told apart by reference.
    private static Func<IServiceProvider, CancellationToken, Task> CreateWorkItem(int number) =>
        (_, _) => Task.FromResult(number);

    private async Task<List<Func<IServiceProvider, CancellationToken, Task>>> FillQueueAsync()
    {
        var workItems = Enumerable.Range(0, BackgroundTaskQueue.Capacity)
            .Select(CreateWorkItem)
            .ToList();

        foreach (var workItem in workItems)
            await _queue.EnqueueAsync(workItem, CancellationToken.None).AsTask().WaitAsync(Timeout);

        return workItems;
    }

    private async Task<List<Func<IServiceProvider, CancellationToken, Task>>> DequeueAsync(int count)
    {
        var workItems = new List<Func<IServiceProvider, CancellationToken, Task>>();

        for (var i = 0; i < count; i++)
            workItems.Add(await _queue.DequeueAsync(CancellationToken.None).AsTask().WaitAsync(Timeout));

        return workItems;
    }

    private async Task AssertQueueIsEmptyAsync()
    {
        using var cts = new CancellationTokenSource();
        var dequeue = _queue.DequeueAsync(cts.Token).AsTask();

        dequeue.IsCompleted.Should().BeFalse("the queue should be empty");

        await cts.CancelAsync();
        await dequeue.Invoking(t => t.WaitAsync(Timeout))
            .Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task DequeueAsync_SeveralItems_ReturnsThemInEnqueueOrder()
    {
        // Arrange
        var enqueued = await FillQueueAsync();

        // Act
        var dequeued = await DequeueAsync(enqueued.Count);

        // Assert
        dequeued.SequenceEqual(enqueued).Should().BeTrue();
    }

    [Fact]
    public async Task EnqueueAsync_CancelledWhileQueueIsFull_ThrowsAndKeepsOnlyQueuedItems()
    {
        // Arrange
        var enqueued = await FillQueueAsync();
        using var cts = new CancellationTokenSource();

        // Act
        var blockedEnqueue = _queue.EnqueueAsync(CreateWorkItem(-1), cts.Token).AsTask();
        var waitedForSpace = !blockedEnqueue.IsCompleted;
        await cts.CancelAsync();

        // Assert
        waitedForSpace.Should().BeTrue();
        await blockedEnqueue.Invoking(t => t.WaitAsync(Timeout))
            .Should().ThrowAsync<OperationCanceledException>();

        (await DequeueAsync(enqueued.Count)).SequenceEqual(enqueued).Should().BeTrue();
        await AssertQueueIsEmptyAsync();
    }

    [Fact]
    public async Task DequeueAsync_CancelledWhileQueueIsEmpty_ThrowsAndLosesNoLaterItem()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        var workItem = CreateWorkItem(1);

        // Act
        var blockedDequeue = _queue.DequeueAsync(cts.Token).AsTask();
        var waitedForItem = !blockedDequeue.IsCompleted;
        await cts.CancelAsync();

        // Assert
        waitedForItem.Should().BeTrue();
        await blockedDequeue.Invoking(t => t.WaitAsync(Timeout))
            .Should().ThrowAsync<OperationCanceledException>();

        // The cancelled reader must not swallow the next item.
        await _queue.EnqueueAsync(workItem, CancellationToken.None);
        (await DequeueAsync(1)).Single().Should().BeSameAs(workItem);
    }

    [Fact]
    public async Task EnqueueAsync_QueueIsFull_WaitsForSpaceAndDropsNothing()
    {
        // Arrange
        var enqueued = await FillQueueAsync();
        var extraItem = CreateWorkItem(BackgroundTaskQueue.Capacity);

        // Act
        var blockedEnqueue = _queue.EnqueueAsync(extraItem, CancellationToken.None).AsTask();
        var waitedForSpace = !blockedEnqueue.IsCompleted;
        var dequeued = await DequeueAsync(1);
        await blockedEnqueue.WaitAsync(Timeout);
        dequeued.AddRange(await DequeueAsync(BackgroundTaskQueue.Capacity));

        // Assert
        waitedForSpace.Should().BeTrue();
        dequeued.SequenceEqual(enqueued.Append(extraItem)).Should().BeTrue();
        await AssertQueueIsEmptyAsync();
    }

    [Fact]
    public async Task EnqueueAsync_ConcurrentWritersBeyondCapacity_DeliversEveryItemOnce()
    {
        // Arrange
        const int writerCount = 5;
        const int itemsPerWriter = BackgroundTaskQueue.Capacity;
        var workItems = Enumerable.Range(0, writerCount * itemsPerWriter)
            .Select(CreateWorkItem)
            .ToList();

        // Act
        var writers = workItems.Chunk(itemsPerWriter)
            .Select(chunk => Task.Run(async () =>
            {
                foreach (var workItem in chunk)
                    await _queue.EnqueueAsync(workItem, CancellationToken.None);
            }))
            .ToList();
        var dequeued = await DequeueAsync(workItems.Count);
        await Task.WhenAll(writers).WaitAsync(Timeout);

        // Assert
        dequeued.Should().HaveCount(workItems.Count);
        dequeued.ToHashSet().SetEquals(workItems).Should().BeTrue();
        await AssertQueueIsEmptyAsync();
    }

    [Fact]
    public async Task EnqueueAsync_NullWorkItem_ThrowsArgumentNullException()
    {
        // Act
        var act = async () => await _queue.EnqueueAsync(null!, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ArgumentNullException>();
    }
}
