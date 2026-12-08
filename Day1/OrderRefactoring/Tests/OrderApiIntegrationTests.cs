
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OrderRefactoring.Data;
using OrderRefactoring.Models;
using Xunit;

namespace OrderRefactoring.Tests;

public class OrderApiIntegrationTests
{
    [Fact]
    public async Task PostOrder_WithValidRequest_ReturnsCreated()
    {
        using var factory = new OrderApiFactory();
        using var client = factory.CreateClient();

        var request = new
        {
            custId = 1,
            items = new[]
            {
                new { pid = 1, q = 1 }
            },
            coupon = "",
            addr = "Pune Maharashtra"
        };

        var response = await client.PostAsJsonAsync("/api/orders", request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var result =
            await response.Content.ReadFromJsonAsync<CreateOrderResponse>();

        Assert.NotNull(result);
        Assert.True(result.OrderId > 0);
    }
}

public class OrderApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection =
        new("Data Source=:memory:");

    public OrderApiFactory()
    {
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ShopContext>();
            services.RemoveAll<DbContextOptions<ShopContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ShopContext>>();

            services.AddDbContext<ShopContext>(options =>
                options.UseSqlite(_connection));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            _connection.Dispose();
        }
    }
}
