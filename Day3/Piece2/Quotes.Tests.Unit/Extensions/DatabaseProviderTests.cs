using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Piece2.Data;
using Piece2.Extensions;
using Piece2.Models;

namespace Quotes.Tests.Unit.Extensions;

// Which database provider the app registers. Nothing here opens a connection.
public class DatabaseProviderTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Sqlite")]
    public void AddInfrastructure_DefaultOrSqlite_UsesSqliteWithoutRetries(string? provider)
    {
        // Arrange
        using var services = Build(provider, "Data Source=:memory:");
        using var scope = services.CreateScope();

        // Act
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        // Assert
        db.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.Sqlite");
        db.Database.CreateExecutionStrategy().RetriesOnFailure.Should().BeFalse();
    }

    [Theory]
    [InlineData("SqlServer")]
    [InlineData(" sqlserver ")]
    public void AddInfrastructure_SqlServer_UsesSqlServerWithRetriesAndUniqueEmail(string provider)
    {
        // Arrange: the connection string shape used in Azure, without any password.
        using var services = Build(provider,
            "Server=tcp:unused.database.windows.net;Database=quotes;" +
            "Authentication=Active Directory Managed Identity;Encrypt=True");
        using var scope = services.CreateScope();

        // Act
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var email = db.Model.FindEntityType(typeof(User))!.FindProperty(nameof(User.Email))!;

        // Assert
        db.Database.ProviderName.Should().Be("Microsoft.EntityFrameworkCore.SqlServer");
        db.Database.CreateExecutionStrategy().RetriesOnFailure.Should().BeTrue();
        email.GetMaxLength().Should().Be(256);
        email.GetContainingIndexes().Should().ContainSingle(index => index.IsUnique);
    }

    [Fact]
    public void AddInfrastructure_UnknownProvider_Throws()
    {
        // Act
        var act = () => Build("Postgres", "unused");

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*Database:Provider*postgres*");
    }

    private static ServiceProvider Build(string? provider, string connectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = provider,
                ["ConnectionStrings:Quotes"] = connectionString
            })
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddInfrastructure(configuration)
            .BuildServiceProvider();
    }
}
