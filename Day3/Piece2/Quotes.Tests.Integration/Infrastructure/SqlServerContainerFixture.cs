using System.Security.Cryptography;
using Testcontainers.MsSql;

namespace Quotes.Tests.Integration.Infrastructure;

// One SQL Server 2022 container for the whole test run: started before the first test,
// disposed (stopped and removed) after the last one. Tests never share a database inside it:
// each QuotesApiFactory creates and drops its own (see QuotesApiFactory).
public sealed class SqlServerContainerFixture : IAsyncLifetime
{
    public const string Image = "mcr.microsoft.com/mssql/server:2022-latest";

    // Generated per run and never written to source, logs or CI configuration.
    // Upper + lower + digit + symbol satisfies SQL Server's sa password policy.
    private static readonly string SaPassword =
        $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}";

    private readonly MsSqlContainer _container = new MsSqlBuilder(Image)
        .WithPassword(SaPassword)
        .Build();

    // Connection string to the server's master database, read from the running container.
    public string ServerConnectionString => _container.GetConnectionString();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

// Every integration test class joins this collection, so they all share the one container above.
[CollectionDefinition(Name)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerContainerFixture>
{
    public const string Name = "SQL Server";
}
