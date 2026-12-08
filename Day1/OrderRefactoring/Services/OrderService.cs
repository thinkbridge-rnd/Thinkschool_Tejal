using OrderRefactoring.Models;
using OrderRefactoring.Repositories;
using Microsoft.Extensions.Logging;
using OrderRefactoring.Exceptions;
using OrderRefactoring.Services.Discounts;

namespace OrderRefactoring.Services;

public class OrderService : IOrderService
{
    private readonly IOrderRepository _repository;
    private readonly ILogger<OrderService> _logger;
    private readonly IEnumerable<IDiscountStrategy> _discountStrategies;

    public OrderService(
        IOrderRepository repository,
        ILogger<OrderService> logger,
        IEnumerable<IDiscountStrategy> discountStrategies)
    {
        _repository = repository;
        _logger = logger;
        _discountStrategies = discountStrategies;
    }

    public async Task<CreateOrderResponse> CreateOrderAsync(
        CreateOrderRequest request,
        CancellationToken ct)
    {
        // 1. Validate request
        var errors = new Dictionary<string, string[]>();

        if (request is null)
            errors["request"] = ["Request is required."];

        if (request is not null)
        {
            if (request.custId <= 0)
                errors["custId"] = ["Invalid customer ID."];

            if (request.items is null || request.items.Count == 0)
                errors["items"] = ["At least one order item is required."];

            if (string.IsNullOrWhiteSpace(request.addr))
                errors["addr"] = ["Address is required."];
            else if (request.addr.Trim().Length <= 5)
                errors["addr"] = ["Address must be longer than 5 characters."];

            if (request.items is not null)
            {
                foreach (var item in request.items)
                {
                    if (item.q <= 0 || item.q > 100)
                        errors["items"] = ["Each quantity must be between 1 and 100."];

                    if (item.pid <= 0)
                        errors["items"] = ["Each product ID must be positive."];
                }
            }
        }

        if (errors.Count > 0)
            throw new OrderValidationException(errors);

        // 2. Get customer
        var customer = await _repository.GetCustomerByIdAsync(
            request.custId, ct);

        if (customer is null)
            throw new CustomerNotFoundException();

        if (customer.IsBlocked)
            throw new CustomerBlockedException();

        // 3. Check duplicate customer email
        var emailCount = await _repository.CountCustomersByEmailAsync(
            customer.Email, ct);

        // 4. Validate products and prepare order items
        var orderItems = new List<OrderItem>();
        var products = new Dictionary<int, Product>();
        var categoryCounts = new Dictionary<string, int>();

        foreach (var item in request.items)
        {
            var product = await _repository.GetProductByIdAsync(
                item.pid, ct);

            if (product is null || !product.IsActive)
            {
                throw ValidationError(
                    "items", $"Product {item.pid} is unavailable.");
            }

            if (!products.ContainsKey(product.Id))
                products.Add(product.Id, product);

            if (!categoryCounts.ContainsKey(product.Category))
            {
                var count = await _repository.CountProductsByCategoryAsync(
                    product.Category, ct);

                categoryCounts.Add(product.Category, count);
            }

            orderItems.Add(new OrderItem
            {
                ProductId = product.Id,
                Qty = item.q,
                UnitPrice = product.Price,
                LineTotal = product.Price * item.q
            });
        }

        // 5. Check total requested stock per product
        var requestedQuantities = orderItems
            .GroupBy(i => i.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(i => i.Qty));

        foreach (var entry in requestedQuantities)
        {
            var product = products[entry.Key];

            if (product.Stock < entry.Value)
            {
                throw ValidationError(
                    "items", $"Insufficient stock for {product.Name}.");
            }
        }

        // 6. Calculate subtotal
        var subTotal = orderItems.Sum(i => i.LineTotal);

        // 7-8. Calculate discounts (tier, order value, category, coupon).
        // Strategies run in DI registration order; the 40% cap is applied here
        // so no strategy can bypass it.
        var discountContext = new DiscountContext(
            customer,
            orderItems,
            products,
            categoryCounts,
            subTotal,
            request.coupon);

        decimal discount = 0m;

        foreach (var strategy in _discountStrategies)
            discount += strategy.Calculate(discountContext);

        discount = Math.Min(discount, subTotal * 0.40m);

        // 9. Calculate tax and shipping
        var afterDiscount = subTotal - discount;
        var tax = afterDiscount * 0.18m;

        decimal shipping = afterDiscount < 750 ? 12.5m : 0m;

        if (request.addr.Contains(
            "remote", StringComparison.OrdinalIgnoreCase))
        {
            shipping += 30m;
        }

        var grandTotal = afterDiscount + tax + shipping;

        // 10. Check customer credit limit
        var pendingTotal = await _repository.GetPendingOrdersTotalAsync(
            customer.Id, ct);

        if (customer.OutstandingBalance + pendingTotal + grandTotal
            > customer.CreditLimit)
        {
            throw ValidationError(
                "creditLimit", "Customer credit limit exceeded.");
        }

        // 11. Create order and attach items
        var order = new Order
        {
            CustomerId = customer.Id,
            OrderDate = DateTime.UtcNow,
            SubTotal = subTotal,
            Discount = discount,
            Tax = tax,
            Shipping = shipping,
            Total = grandTotal,
            Status = emailCount > 1 ? "REVIEW" : "PENDING",
            Address = request.addr.Trim(),
            Items = orderItems
        };

        // 12. Update stock and customer balance
        foreach (var entry in requestedQuantities)
        {
            products[entry.Key].Stock -= entry.Value;
        }

        customer.OutstandingBalance += grandTotal;

        // 13. Save everything together
        await _repository.AddOrderAsync(order, ct);
        await _repository.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Order {OrderId} created for customer {CustomerId} with total {Total}",
            order.Id,
            customer.Id,
            grandTotal);

        // 14. Return typed response
        return new CreateOrderResponse
        {
            OrderId = order.Id,
            SubTotal = subTotal,
            Discount = discount,
            Tax = tax,
            Shipping = shipping,
            Total = grandTotal,
            Status = order.Status
        };
    }

    private static OrderValidationException ValidationError(
        string field,
        string message)
    {
        return new OrderValidationException(
            new Dictionary<string, string[]>
            {
                [field] = [message]
            });
    }
}