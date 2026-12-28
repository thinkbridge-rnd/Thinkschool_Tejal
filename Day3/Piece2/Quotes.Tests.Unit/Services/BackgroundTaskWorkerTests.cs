using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Piece2.Services;

namespace Quotes.Tests.Unit.Services;

public sealed class BackgroundTaskWorkerTests : IAsyncDisposable
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly BackgroundTaskQueue _queue = new();
    private readonly RecordingLogger _logger = new();
    private readonly ServiceProvider _services;
    private readonly BackgroundTaskWorker _worker;

    public BackgroundTaskWorkerTests()
    {
        _services = new ServiceCollection()
            .AddScoped<ScopedProbe>()
            .BuildServiceProvider(validateScopes: true);

        _worker = new BackgroundTaskWorker(
            _queue, _services.GetRequiredService<IServiceScopeFactory>(), _logger);
    }

    public async ValueTask DisposeAsync()
    {
        await StopWorkerAsync();
        _worker.Dispose();
        await _services.DisposeAsync();
    }

    private Task StartWorkerAsync() => _worker.StartAsync(CancellationToken.None);

    private Task StopWorkerAsync() =>
        _worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);

    private ValueTask EnqueueAsync(Func<IServiceProvider, CancellationToken, Task> workItem) =>
        _queue.EnqueueAsync(workItem, CancellationToken.None);

    private static TaskCompletionSource CreateSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Completes when every item queued before it has finished, including its scope disposal.
    private async Task WaitForQueuedItemsAsync()
    {
        var reached = CreateSignal();

        await EnqueueAsync((_, _) =>
        {
            reached.SetResult();
            return Task.CompletedTask;
        });

        await reached.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task ExecuteAsync_QueuedItem_RunsIt()
    {
        // Arrange
        var executed = CreateSignal();
        await EnqueueAsync((_, _) =>
        {
            executed.SetResult();
            return Task.CompletedTask;
        });

        // Act
        await StartWorkerAsync();

        // Assert
        await executed.Invoking(e => e.Task.WaitAsync(Timeout)).Should().NotThrowAsync();
    }

    [Fact]
    public async Task ExecuteAsync_EachItem_GetsItsOwnScopeDisposedAfterwards()
    {
        // Arrange
        var probes = new List<ScopedProbe>();
        var disposedWhileRunning = new List<bool>();

        async Task WorkItem(IServiceProvider services, CancellationToken ct)
        {
            // validateScopes makes this throw if the root provider is passed in.
            var probe = services.GetRequiredService<ScopedProbe>();
            await Task.Yield();
            probes.Add(probe);
            disposedWhileRunning.Add(probe.IsDisposed);
        }

        await EnqueueAsync(WorkItem);
        await EnqueueAsync(WorkItem);

        // Act
        await StartWorkerAsync();
        await WaitForQueuedItemsAsync();

        // Assert
        probes.Should().HaveCount(2);
        probes[0].Should().NotBeSameAs(probes[1]);
        disposedWhileRunning.Should().Equal(false, false);
        probes.Should().OnlyContain(p => p.IsDisposed);
    }

    public static TheoryData<Exception> TaskFailures => new()
    {
        new InvalidOperationException("Test failure"),
        // Cancelled for its own reasons, not because the application is stopping.
        new TaskCanceledException("Test timeout")
    };

    [Theory]
    [MemberData(nameof(TaskFailures))]
    public async Task ExecuteAsync_ItemThrows_LogsErrorAndRunsNextItem(Exception failure)
    {
        // Arrange
        await EnqueueAsync((_, _) => Task.FromException(failure));

        // Act
        await StartWorkerAsync();
        await WaitForQueuedItemsAsync();

        // Assert
        _worker.ExecuteTask!.IsCompleted.Should().BeFalse("the worker should still be running");
        _logger.Errors.Should().ContainSingle().Which.Should().BeSameAs(failure);
    }

    [Fact]
    public async Task StopAsync_WaitingForAnItem_ExitsCleanly()
    {
        // Arrange (the queue is empty again once this returns)
        await StartWorkerAsync();
        await WaitForQueuedItemsAsync();

        // Act
        await StopWorkerAsync();

        // Assert
        _worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        _logger.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task StopAsync_ItemRunning_CancelsItAndLeavesQueuedItemsUnrun()
    {
        // Arrange
        var running = CreateSignal();
        var pendingItemRan = false;
        ScopedProbe? probe = null;

        await EnqueueAsync(async (services, ct) =>
        {
            probe = services.GetRequiredService<ScopedProbe>();
            running.SetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
        });
        await EnqueueAsync((_, _) =>
        {
            pendingItemRan = true;
            return Task.CompletedTask;
        });

        await StartWorkerAsync();
        await running.Task.WaitAsync(Timeout);

        // Act
        await StopWorkerAsync();

        // Assert
        _worker.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        probe!.IsDisposed.Should().BeTrue();
        pendingItemRan.Should().BeFalse("shutdown does not drain the queue");
        _logger.Errors.Should().BeEmpty();
    }

    private sealed class ScopedProbe : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    private sealed class RecordingLogger : ILogger<BackgroundTaskWorker>
    {
        private readonly ConcurrentQueue<Exception?> _errors = new();

        public IReadOnlyCollection<Exception?> Errors => _errors;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
                _errors.Enqueue(exception);
        }
    }
}
