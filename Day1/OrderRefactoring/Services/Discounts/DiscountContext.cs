using OrderRefactoring.Models;

namespace OrderRefactoring.Services.Discounts;

public sealed record DiscountContext(
    Customer Customer,
    IReadOnlyList<OrderItem> Items,
    IReadOnlyDictionary<int, Product> Products,
    IReadOnlyDictionary<string, int> CategoryCounts,
    decimal SubTotal,
    string? Coupon);
