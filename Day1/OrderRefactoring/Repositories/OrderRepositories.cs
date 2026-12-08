using OrderRefactoring.Data;
using OrderRefactoring.Models;

using Microsoft.EntityFrameworkCore;

namespace OrderRefactoring.Repositories;

public class OrderRepository : IOrderRepository
{
    private readonly ShopContext _context;

    public OrderRepository(ShopContext context)
    {
        _context = context;
    }

    public async Task<Customer?> GetCustomerByIdAsync(
        int customerId,
        CancellationToken ct)
    {
        return await _context.Customers
            .FirstOrDefaultAsync(c => c.Id == customerId, ct);
    }

    public async Task<Product?> GetProductByIdAsync(
        int productId,
        CancellationToken ct)
    {
        return await _context.Products
            .FirstOrDefaultAsync(p => p.Id == productId, ct);
    }

    public async Task<int> CountCustomersByEmailAsync(
        string email,
        CancellationToken ct)
    {
        return await _context.Customers
            .CountAsync(c => c.Email == email, ct);
    }

    public async Task<int> CountProductsByCategoryAsync(
        string category,
        CancellationToken ct)
    {
        return await _context.Products
            .CountAsync(p => p.Category == category, ct);
    }

    public async Task<decimal> GetPendingOrdersTotalAsync(
        int customerId,
        CancellationToken ct)
    {
        return await _context.Orders
            .Where(o =>
                o.CustomerId == customerId &&
                o.Status == "PENDING")
            .SumAsync(o => (decimal?)o.Total, ct) ?? 0m;
    }

    public async Task AddOrderAsync(
        Order order,
        CancellationToken ct)
    {
        await _context.Orders.AddAsync(order, ct);
    }

    public async Task SaveChangesAsync(CancellationToken ct)
    {
        await _context.SaveChangesAsync(ct);
    }
}