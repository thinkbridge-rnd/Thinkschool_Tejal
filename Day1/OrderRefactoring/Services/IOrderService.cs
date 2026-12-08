using OrderRefactoring.Models;

namespace OrderRefactoring.Services;

public interface IOrderService
{
    Task<CreateOrderResponse> CreateOrderAsync(
        CreateOrderRequest request,
        CancellationToken ct);
}