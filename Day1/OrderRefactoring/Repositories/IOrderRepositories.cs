using OrderRefactoring.Models;

namespace OrderRefactoring.Repositories;

public interface IOrderRepository
{
    Task<Customer?> GetCustomerByIdAsync(
        int customerId,
        CancellationToken ct);

    Task<Product?> GetProductByIdAsync(
        int productId,
        CancellationToken ct);

    Task<int> CountCustomersByEmailAsync(
        string email,
        CancellationToken ct);

    Task<int> CountProductsByCategoryAsync(
        string category,
        CancellationToken ct);

    Task<decimal> GetPendingOrdersTotalAsync(
        int customerId,
        CancellationToken ct);

    Task AddOrderAsync(
        Order order,
        CancellationToken ct);

    Task SaveChangesAsync(CancellationToken ct);
}