using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Quotes.Tests.Integration.Infrastructure;

// A throwaway Redis for one test.
public sealed class RedisServer : IAsyncDisposable
{
    private const int Port = 6379;

    private readonly IContainer _container = new ContainerBuilder("redis:7-alpine")
        .WithPortBinding(Port, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("redis-cli", "ping"))
        .Build();

    // Only after StartAsync.
    public string ConnectionString => $"127.0.0.1:{_container.GetMappedPublicPort(Port)}";

    public Task StartAsync() => _container.StartAsync();

    public async Task<string> CliAsync(params string[] command)
    {
        var result = await _container.ExecAsync(["redis-cli", .. command]);
        return result.ExitCode == 0
            ? result.Stdout.Trim()
            : throw new InvalidOperationException($"redis-cli failed: {result.Stderr}");
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
