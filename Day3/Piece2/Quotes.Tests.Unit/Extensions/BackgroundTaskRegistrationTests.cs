using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Piece2.Extensions;
using Piece2.Services;

namespace Quotes.Tests.Unit.Extensions;

// The background queue and worker as AddInfrastructure registers them.
public class BackgroundTaskRegistrationTests
{
    // Only stops a broken test from hanging; no test waits this long when it passes.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static IServiceCollection CreateServices() =>
        new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(new ConfigurationBuilder().Build());

    [Fact]
    public void AddInfrastructure_QueueAndWorker_AreEachRegisteredOnce()
    {
        // Act
        var services = CreateServices();

        // Assert
        services.Where(s => s.ServiceType == typeof(IBackgroundTaskQueue))
            .Should().ContainSingle()
            .Which.Lifetime.Should().Be(ServiceLifetime.Singleton);
        services.Where(s => s.ServiceType == typeof(IHostedService) &&
                            s.ImplementationType == typeof(BackgroundTaskWorker))
            .Should().ContainSingle();
        services.Should().NotContain(s => s.ServiceType == typeof(BackgroundTaskWorker));
    }

    [Fact]
    public async Task AddInfrastructure_ItemEnqueuedFromRequestScope_IsRunByRegisteredWorker()
    {
        // Arrange
        await using var provider = CreateServices().BuildServiceProvider(validateScopes: true);
        var worker = provider.GetServices<IHostedService>()
            .OfType<BackgroundTaskWorker>().Single();
        var executed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await worker.StartAsync(CancellationToken.None);

        // Act (a scope stands in for an HTTP request)
        await using (var requestScope = provider.CreateAsyncScope())
        {
            await requestScope.ServiceProvider.GetRequiredService<IBackgroundTaskQueue>()
                .EnqueueAsync((_, _) =>
                {
                    executed.SetResult();
                    return Task.CompletedTask;
                }, CancellationToken.None);
        }

        // Assert
        await executed.Invoking(e => e.Task.WaitAsync(Timeout)).Should().NotThrowAsync();
        await worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);
    }
}
