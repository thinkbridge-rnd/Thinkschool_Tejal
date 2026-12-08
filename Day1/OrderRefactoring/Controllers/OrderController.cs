using OrderRefactoring.Exceptions;
using OrderRefactoring.Models;
using OrderRefactoring.Services;
using Microsoft.AspNetCore.Mvc;

namespace OrderRefactoring.Controllers;

[ApiController]
[Route("api/orders")]
public class OrderController : ControllerBase
{
    private readonly IOrderService _orderService;
    private readonly ILogger<OrderController> _logger;

    public OrderController(
        IOrderService orderService,
        ILogger<OrderController> logger)
    {
        _orderService = orderService;
        _logger = logger;
    }

    [HttpPost]
    [ProducesResponseType(typeof(CreateOrderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CreateOrderResponse>> CreateOrder(
        [FromBody] CreateOrderRequest request,
        CancellationToken ct)
    {
        try
        {
            var response = await _orderService.CreateOrderAsync(request, ct);

            return StatusCode(StatusCodes.Status201Created, response);
        }
        catch (OrderValidationException ex)
        {
           return BadRequest(new ValidationProblemDetails(
    new Dictionary<string, string[]>(ex.Errors))
{
    Status = StatusCodes.Status400BadRequest
});
        }
        catch (CustomerNotFoundException ex)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = ex.Message
            });
        }
        catch (CustomerBlockedException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = ex.Message
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An unexpected error occurred while creating an order.");

            throw;
        }
    }
}