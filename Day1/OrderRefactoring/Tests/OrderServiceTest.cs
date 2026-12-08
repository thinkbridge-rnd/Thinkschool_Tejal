
using Xunit;
using OrderRefactoring.Services;
using OrderRefactoring.Repositories;
using OrderRefactoring.Exceptions;
using Microsoft.Extensions.Logging.Abstractions;
using OrderRefactoring.Models;
using OrderRefactoring.Services.Discounts;

namespace OrderRefactoring.Tests;

public class OrderServiceTest
{
    //Test:validation rejects orders with negative quantity
    [Fact]
    public async Task CreateOrderAsync_NegativeQuantity_ThrowsValidationException()
    {
        // Arrange
        var repository = new FakeOrderRepository
        {
            TestCustomer = new Customer
            {
                Id = 1,
                Name = "Test Customer",
                Email = "test@example.com",
                Tier = "GOLD",
                IsBlocked = false,
                CreditLimit = 10000,
                OutstandingBalance = 0
            },
            TestProduct = new Product
            {
                Id = 1,
                Name = "Test Product",
                Category = "Electronics",
                Price = 100,
                Stock = 10,
                IsActive = true
            }
        };
        var service = CreateService(repository);

        var request = new CreateOrderRequest
        {
            custId = 1,
            addr = "Pune Maharashtra",
            items = new List<ItemReq>
            {
                new ItemReq { pid = 1, q = -1 }
            }
        };

        // Act
        var exception = await Assert.ThrowsAsync<OrderValidationException>(
            () => service.CreateOrderAsync(request, CancellationToken.None));

        // Assert
        Assert.Contains("items", exception.Errors.Keys);
    }

    // Test: validation rejects orders with zero quantity
    [Fact]
    public async Task CreateOrderAsync_ZeroQuantity_ThrowsValidationException()
    {
        // Arrange
        var repository = new FakeOrderRepository
        {
            TestCustomer = new Customer
            {
                Id = 1,
                Name = "Test Customer",
                Email = "",
                Tier = "GOLD",
                IsBlocked = false,
                CreditLimit = 10000,
                OutstandingBalance = 0
            },
            TestProduct = new Product
            {
                Id = 1,
                Name = "Test Product",
                Category = "Electronics",
                Price = 100,
                Stock = 10,
                IsActive = true
            }
        };
        var service = CreateService(repository);
        // Create an order request with quantity 0 and assert that OrderValidationException is thrown.
        var request = new CreateOrderRequest
        {
            custId = 1,
            addr = "Pune Maharashtra",
            items = new List<ItemReq>
            {
                new ItemReq { pid = 1, q = 0 }
            }
        };

        // Act & Assert: verify that zero quantity throws OrderValidationException.
        var exception = await Assert.ThrowsAsync<OrderValidationException>(
            () => service.CreateOrderAsync(request, CancellationToken.None));

        // Assert: the validation error should be associated with items.
        Assert.Contains("items", exception.Errors.Keys);
    }

    [Fact]
    public async Task CreateOrderAsync_InvalidCustomerId_ThrowsValidationException()
    {
        // Arrange
        var repository = new FakeOrderRepository();
        var service = CreateService(repository);

        var request = new CreateOrderRequest
        {
            custId = 0,
            addr = "Pune Maharashtra",
            items = new List<ItemReq>
            {
                new ItemReq { pid = 1, q = 1 }
            }
        };

        // Act
        var exception = await Assert.ThrowsAsync<OrderValidationException>(
            () => service.CreateOrderAsync(request, CancellationToken.None));

        // Assert
        Assert.Contains("custId", exception.Errors.Keys);
    }

    [Fact]
    public async Task CreateOrderAsync_CustomerNotFound_ThrowsCustomerNotFoundException()
    {
        // Arrange
        var repository = new FakeOrderRepository();
        var service = CreateService(repository);

        var request = new CreateOrderRequest
        {
            custId = 1,
            addr = "Pune Maharashtra",
            items = new List<ItemReq>
            {
                new ItemReq { pid = 1, q = 1 }
            }
        };

        // Act & Assert
        await Assert.ThrowsAsync<CustomerNotFoundException>(
            () => service.CreateOrderAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task CreateOrderAsync_ValidRequest_CreatesOrderSuccessfully()
    {
        // Arrange
        var repository = new FakeOrderRepository
        {
            TestCustomer = new Customer
            {
                Id = 1,
                Name = "Test Customer",
                Email = "test@example.com",
                Tier = "GOLD",
                IsBlocked = false,
                CreditLimit = 10000,
                OutstandingBalance = 0
            },
            TestProduct = new Product
            {
                Id = 1,
                Name = "Test Product",
                Category = "Electronics",
                Price = 100,
                Stock = 10,
                IsActive = true
            }
        };

        var service = CreateService(repository);

        var request = new CreateOrderRequest
        {
            custId = 1,
            addr = "Pune Maharashtra",
            items = new List<ItemReq>
            {
                new ItemReq { pid = 1, q = 1 }
            }
        };

        // Act
        var result = await service.CreateOrderAsync(
            request, CancellationToken.None);

        // Assert
        Assert.True(result.OrderId > 0);
        Assert.Equal(100m, result.SubTotal);
        Assert.Equal(10m, result.Discount);
        Assert.Equal(16.2m, result.Tax);
        Assert.Equal(12.5m, result.Shipping);
        Assert.Equal(118.7m, result.Total);

        Assert.NotNull(repository.AddedOrder);
        Assert.Equal(9, repository.TestProduct!.Stock);
        Assert.Equal(118.7m, repository.TestCustomer!.OutstandingBalance);
    }

    private static OrderService CreateService(IOrderRepository repository)
    {
        IDiscountStrategy[] strategies =
        {
            new CustomerTierDiscountStrategy(),
            new OrderValueDiscountStrategy(),
            new CategoryDiscountStrategy(),
            new CouponDiscountStrategy()
        };

        return new OrderService(
            repository,
            NullLogger<OrderService>.Instance,
            strategies);
    }

    private class FakeOrderRepository : IOrderRepository
    {
        public Customer? TestCustomer { get; set; }
        public Product? TestProduct { get; set; }
        public Order? AddedOrder { get; private set; }

        public Task<Customer?> GetCustomerByIdAsync(int customerId, CancellationToken ct)
            => Task.FromResult(TestCustomer);

        public Task<Product?> GetProductByIdAsync(int productId, CancellationToken ct)
            => Task.FromResult(TestProduct);

        public Task<int> CountCustomersByEmailAsync(string email, CancellationToken ct)
            => Task.FromResult(0);

        public Task<int> CountProductsByCategoryAsync(string category, CancellationToken ct)
            => Task.FromResult(0);

        public Task<decimal> GetPendingOrdersTotalAsync(int customerId, CancellationToken ct)
            => Task.FromResult(0m);

        public Task AddOrderAsync(Order order, CancellationToken ct)
        {
            order.Id = 1;
            AddedOrder = order;
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken ct)
            => Task.CompletedTask;
    }
}
